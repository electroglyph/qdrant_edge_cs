pub(crate) mod config;
pub(crate) mod error;
pub(crate) mod filter;
pub(crate) mod formula;
pub(crate) mod handles;
pub(crate) mod json;
pub(crate) mod ops;
pub(crate) mod query;
pub(crate) mod types;
pub(crate) mod update;

pub(crate) use error::{ApiError, Result};
use error::{STATUS_OK, STATUS_OPERATION_ERROR};

use std::cell::RefCell;
use std::ffi::{CStr, CString, c_char};
use std::panic::AssertUnwindSafe;
use std::path::{Path, PathBuf};

use crate::json::parse_object;

thread_local! {
    static LAST_ERROR: RefCell<CString> =
        RefCell::new(CString::new("").expect("empty string contains no nul byte"));
}

/// Record the detail behind a non-zero status. The C# side copies the string
/// immediately and never frees it, so thread-local storage (never null, valid
/// until the next call on this thread) is the right lifetime.
pub(crate) fn set_last_error(msg: &str) {
    let owned =
        CString::new(msg).unwrap_or_else(|_| CString::new(msg.replace('\0', "")).unwrap_or_default());
    LAST_ERROR.with(|slot| *slot.borrow_mut() = owned);
}

/// Detail behind the last non-zero status on this thread. Never null; empty
/// string when the last call succeeded.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_last_error() -> *const c_char {
    LAST_ERROR.with(|slot| slot.borrow().as_ptr())
}

/// Release a response string previously returned through `out_response`.
/// Null-safe: C# passes null when the call produced no response.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_free_string(ptr: *mut c_char) {
    if ptr.is_null() {
        return;
    }
    unsafe {
        drop(CString::from_raw(ptr));
    }
}

/// Store `s` in `out`, transferring ownership to the caller. A null `out`
/// pointer means the caller passed no storage; ignore it.
fn out_string(out: *mut *mut c_char, s: &str) {
    if out.is_null() {
        return;
    }
    let owned =
        CString::new(s).unwrap_or_else(|_| CString::new(s.replace('\0', "")).unwrap_or_default());
    unsafe {
        *out = owned.into_raw();
    }
}

/// Borrow a C# UTF-8 string argument. Null and non-UTF-8 pointers are caller
/// bugs, reported as `InvalidArgument`.
fn read_c_str<'a>(ptr: *const c_char) -> Result<&'a str> {
    if ptr.is_null() {
        return Err(ApiError::invalid_argument("string argument is null"));
    }
    unsafe {
        CStr::from_ptr(ptr)
            .to_str()
            .map_err(|_| ApiError::invalid_argument("string argument is not valid UTF-8"))
    }
}

/// Run `run` under `catch_unwind` and translate the outcome to a status code:
/// a panic becomes an `OperationError` (a panic must never unwind into C#),
/// an `Err` is stashed for `qdrant_edge_last_error`, and an empty `Ok`
/// response (used by calls with no meaningful output) yields a null pointer
/// instead of an allocated empty string.
fn invoke(out_response: *mut *mut c_char, run: impl FnOnce() -> Result<String>) -> i32 {
    if !out_response.is_null() {
        unsafe {
            *out_response = std::ptr::null_mut();
        }
    }
    let outcome = std::panic::catch_unwind(AssertUnwindSafe(run));
    let result = match outcome {
        Ok(inner) => inner,
        Err(_) => Err(ApiError {
            status: STATUS_OPERATION_ERROR,
            message: "internal engine panic".to_owned(),
        }),
    };
    match result {
        Ok(response) => {
            set_last_error("");
            if !response.is_empty() {
                out_string(out_response, &response);
            }
            STATUS_OK
        }
        Err(err) => {
            set_last_error(&err.message);
            err.status
        }
    }
}

/// Create a new shard at `path`, failing when segments already exist.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_shard_create(
    path: *const c_char,
    config_json: *const c_char,
    out_handle: *mut isize,
) -> i32 {
    let run = || run_create(path, config_json, out_handle);
    invoke(std::ptr::null_mut(), run)
}

/// Open the shard at `path`, creating it when `config_json` is given. A null
/// `config_json` means no config override.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_shard_load(
    path: *const c_char,
    config_json: *const c_char,
    out_handle: *mut isize,
) -> i32 {
    let run = || run_load(path, config_json, out_handle);
    invoke(std::ptr::null_mut(), run)
}

/// Destroy the shard behind `handle`, releasing its WAL and segment files. An
/// unknown handle means the shard is already gone.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_shard_destroy(handle: isize) -> i32 {
    let run = || -> Result<String> {
        if handles::remove(handle) {
            Ok(String::new())
        } else {
            Err(ApiError::shard_closed())
        }
    };
    invoke(std::ptr::null_mut(), run)
}

/// Dispatch a JSON-in/JSON-out `method` call. A null `request_json` means no
/// request body. `unpack_snapshot` is process-wide and takes no valid handle;
/// every other method requires one.
#[unsafe(no_mangle)]
pub extern "C" fn qdrant_edge_call(
    handle: isize,
    method: *const c_char,
    request_json: *const c_char,
    out_response: *mut *mut c_char,
) -> i32 {
    let run = || -> Result<String> {
        let method = read_c_str(method)?;
        let request = if request_json.is_null() {
            None
        } else {
            Some(read_c_str(request_json)?)
        };
        ops::call(method, handle, request)
    };
    invoke(out_response, run)
}

fn run_create(
    path: *const c_char,
    config_json: *const c_char,
    out_handle: *mut isize,
) -> Result<String> {
    init_handle_output(out_handle)?;
    let path = absolute_shard_path(read_c_str(path)?)?;
    let cfg = parse_config(read_c_str(config_json)?)?;
    let shard = edge::EdgeShard::new(&path, cfg).map_err(ApiError::from)?;
    store_handle(out_handle, shard)
}

fn run_load(
    path: *const c_char,
    config_json: *const c_char,
    out_handle: *mut isize,
) -> Result<String> {
    init_handle_output(out_handle)?;
    let path = absolute_shard_path(read_c_str(path)?)?;
    let cfg = if config_json.is_null() {
        None
    } else {
        Some(parse_config(read_c_str(config_json)?)?)
    };
    if cfg.is_some() {
        std::fs::create_dir_all(&path)
            .map_err(|err| ApiError::operation_error(format!("failed to create shard directory: {err}")))?;
    }
    let shard = edge::EdgeShard::load(&path, cfg).map_err(ApiError::from)?;
    store_handle(out_handle, shard)
}

/// Parse a C# `EdgeConfig` JSON document into the engine config. Validation
/// lives here so an invalid config fails before the engine ever sees it.
fn parse_config(raw: &str) -> Result<edge::EdgeConfig> {
    config::parse_edge_config(&parse_object(raw, "config")?)
}

fn absolute_shard_path(path: &str) -> Result<PathBuf> {
    std::path::absolute(Path::new(path))
        .map_err(|err| ApiError::invalid_argument(format!("invalid shard path: {err}")))
}

fn init_handle_output(out_handle: *mut isize) -> Result<()> {
    if out_handle.is_null() {
        return Err(ApiError::invalid_argument("shard handle output is required"));
    }
    unsafe {
        *out_handle = 0;
    }
    Ok(())
}

fn store_handle(out_handle: *mut isize, shard: edge::EdgeShard) -> Result<String> {
    unsafe {
        *out_handle = handles::insert(shard);
    }
    Ok(String::new())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::error::STATUS_INVALID_ARGUMENT;

    const CONFIG: &CStr = c"{\"VectorData\":{\"\":{\"Size\":4,\"Distance\":2}},\"WalEnabled\":false}";

    #[test]
    fn create_without_handle_storage_leaves_no_shard() {
        let dir = tempfile::tempdir().unwrap();
        let shard_path = dir.path().join("new-shard");
        let path = CString::new(shard_path.to_str().unwrap()).unwrap();

        let status = qdrant_edge_shard_create(path.as_ptr(), CONFIG.as_ptr(), std::ptr::null_mut());

        assert_eq!(status, STATUS_INVALID_ARGUMENT);
        assert!(!shard_path.exists());
    }

    #[test]
    fn failed_load_clears_handle_output() {
        let dir = tempfile::tempdir().unwrap();
        let path = CString::new(dir.path().join("missing").to_str().unwrap()).unwrap();
        let mut handle = 123;

        let status = qdrant_edge_shard_load(path.as_ptr(), std::ptr::null(), &mut handle);

        assert_ne!(status, STATUS_OK);
        assert_eq!(handle, 0);
    }

    #[test]
    fn count_rejects_non_object_and_clears_response_output() {
        let dir = tempfile::tempdir().unwrap();
        let path = CString::new(dir.path().to_str().unwrap()).unwrap();
        let mut handle = 0;
        assert_eq!(
            qdrant_edge_shard_create(path.as_ptr(), CONFIG.as_ptr(), &mut handle),
            STATUS_OK
        );

        let mut response = std::ptr::dangling_mut();
        let status = qdrant_edge_call(handle, c"count".as_ptr(), c"[]".as_ptr(), &mut response);
        qdrant_edge_shard_destroy(handle);

        assert_eq!(status, STATUS_INVALID_ARGUMENT);
        assert!(response.is_null());
    }

    #[test]
    fn sparse_vector_updates_reject_turbo_without_creating_a_field() {
        let dir = tempfile::tempdir().unwrap();
        let path = CString::new(dir.path().to_str().unwrap()).unwrap();
        let mut handle = 0;
        assert_eq!(
            qdrant_edge_shard_create(path.as_ptr(), CONFIG.as_ptr(), &mut handle),
            STATUS_OK
        );

        for datatype in 3..=7 {
            let request = serde_json::json!({
                "kind": "create_sparse_vector", "VectorName": "terms", "Datatype": datatype
            });
            let body = CString::new(request.to_string()).unwrap();
            let mut response = std::ptr::null_mut();
            let status = qdrant_edge_call(handle, c"update".as_ptr(), body.as_ptr(), &mut response);
            assert_eq!(status, STATUS_INVALID_ARGUMENT, "datatype {datatype}");
        }

        let empty = handles::with(handle, |shard| Ok(shard.config().sparse_vectors.is_empty())).unwrap();
        qdrant_edge_shard_destroy(handle);
        assert!(empty);
    }

    #[test]
    fn successful_call_clears_previous_error() {
        let bad_status = qdrant_edge_shard_destroy(0);
        assert_ne!(bad_status, STATUS_OK);
        assert!(!unsafe { CStr::from_ptr(qdrant_edge_last_error()) }.is_empty());

        let dir = tempfile::tempdir().unwrap();
        let path = CString::new(dir.path().to_str().unwrap()).unwrap();
        let mut handle = 0;
        let status = qdrant_edge_shard_create(path.as_ptr(), CONFIG.as_ptr(), &mut handle);

        assert_eq!(status, STATUS_OK);
        assert!(unsafe { CStr::from_ptr(qdrant_edge_last_error()) }.is_empty());
        qdrant_edge_shard_destroy(handle);
    }

    #[test]
    fn create_with_relative_path_keeps_an_absolute_engine_path() {
        let dir = tempfile::Builder::new().tempdir_in(".").unwrap();
        let relative = dir.path().file_name().unwrap().to_str().unwrap();
        let path = CString::new(relative).unwrap();
        let mut handle = 0;
        assert_eq!(
            qdrant_edge_shard_create(path.as_ptr(), CONFIG.as_ptr(), &mut handle),
            STATUS_OK
        );

        let actual = handles::with(handle, |shard| Ok(shard.path().to_path_buf())).unwrap();
        qdrant_edge_shard_destroy(handle);

        assert_eq!(actual, std::env::current_dir().unwrap().join(relative));
    }

    #[test]
    fn json_depth_limit_rejects_overdeep_input() {
        let nested = |depth| format!("{{\"data\":{}0{}}}", "[".repeat(depth), "]".repeat(depth));
        assert!(parse_object(&nested(511), "test").is_ok());
        assert_eq!(
            parse_object(&nested(512), "test").unwrap_err().status,
            STATUS_INVALID_ARGUMENT
        );
    }
}
