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
