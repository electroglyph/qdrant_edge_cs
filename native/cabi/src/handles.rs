use std::collections::HashMap;
use std::sync::atomic::{AtomicIsize, Ordering};
use std::sync::{Arc, LazyLock, Mutex, MutexGuard, RwLock};

use crate::error::{ApiError, Result, STATUS_RECOVERY_FAILED};

type Slot = Arc<RwLock<Option<edge::EdgeShard>>>;

// The table lock only protects handle lookup. Each shard has its own lifecycle lock.
static REGISTRY: LazyLock<Mutex<HashMap<isize, Slot>>> =
    LazyLock::new(|| Mutex::new(HashMap::new()));
static NEXT_ID: AtomicIsize = AtomicIsize::new(1);

fn lock_registry() -> MutexGuard<'static, HashMap<isize, Slot>> {
    REGISTRY.lock().unwrap_or_else(|poisoned| poisoned.into_inner())
}

pub(crate) fn insert(shard: edge::EdgeShard) -> isize {
    let handle = NEXT_ID.fetch_add(1, Ordering::Relaxed);
    lock_registry().insert(handle, Arc::new(RwLock::new(Some(shard))));
    handle
}

pub(crate) fn remove(handle: isize) -> bool {
    let slot = lock_registry().remove(&handle);
    if let Some(slot) = slot {
        // Drain in-flight calls and drop the engine before reporting success.
        drop(slot.write().unwrap_or_else(|err| err.into_inner()).take());
        true
    } else {
        false
    }
}

fn get(handle: isize) -> Result<Slot> {
    lock_registry()
        .get(&handle)
        .cloned()
        .ok_or_else(ApiError::shard_closed)
}

pub(crate) fn with<R>(handle: isize, f: impl FnOnce(&edge::EdgeShard) -> Result<R>) -> Result<R> {
    let slot = get(handle)?;
    let guard = slot.read().unwrap_or_else(|err| err.into_inner());
    f(guard.as_ref().ok_or_else(ApiError::shard_closed)?)
}

pub(crate) fn recover<R>(
    handle: isize,
    f: impl FnOnce(&mut Option<edge::EdgeShard>) -> Result<R>,
) -> Result<R> {
    let slot = get(handle)?;
    let mut guard = slot.write().unwrap_or_else(|err| err.into_inner());
    if guard.is_none() {
        return Err(ApiError::shard_closed());
    }

    let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| f(&mut guard)))
        .unwrap_or_else(|_| Err(ApiError::operation_error("internal engine panic")));
    result.map_err(|mut err| {
        if guard.is_none() {
            err.status = STATUS_RECOVERY_FAILED;
        }
        err
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::error::STATUS_OK;
    use crate::{qdrant_edge_call, qdrant_edge_free_string};
    use std::sync::mpsc;
    use std::time::Duration;

    #[test]
    fn shard_call_completes_while_another_shard_has_an_active_reader() {
        let first_dir = tempfile::tempdir().unwrap();
        let second_dir = tempfile::tempdir().unwrap();
        let first = insert(edge::EdgeShard::new(first_dir.path(), edge::EdgeConfig::default()).unwrap());
        let second = insert(edge::EdgeShard::new(second_dir.path(), edge::EdgeConfig::default()).unwrap());
        std::thread::scope(|scope| {
            with(first, |_| {
                let (send, receive) = mpsc::channel();
                scope.spawn(move || {
                    let _ = send.send(count_status(second));
                });
                assert_eq!(receive.recv_timeout(Duration::from_secs(5)).unwrap(), STATUS_OK);
                Ok(())
            })
            .unwrap();
        });
        assert!(remove(first));
        assert!(remove(second));
    }

    #[test]
    fn calls_resume_after_recovery_releases_the_shard_write_lock() {
        let dir = tempfile::tempdir().unwrap();
        let handle = insert(edge::EdgeShard::new(dir.path(), edge::EdgeConfig::default()).unwrap());
        let status = std::thread::scope(|scope| {
            let mut pending = None;
            recover(handle, |shard| {
                let engine = shard.take().unwrap();
                let (send, receive) = mpsc::channel();
                pending = Some(scope.spawn(move || {
                    send.send(()).unwrap();
                    count_status(handle)
                }));
                receive.recv_timeout(Duration::from_secs(5)).unwrap();
                assert!(get(handle)?.try_read().is_err());
                *shard = Some(engine);
                Ok(())
            })
            .unwrap();
            pending.unwrap().join().unwrap()
        });
        assert_eq!(status, STATUS_OK);
        assert!(remove(handle));
    }

    fn count_status(handle: isize) -> i32 {
        let mut response = std::ptr::null_mut();
        let status = qdrant_edge_call(handle, c"count".as_ptr(), c"{}".as_ptr(), &mut response);
        qdrant_edge_free_string(response);
        status
    }
}
