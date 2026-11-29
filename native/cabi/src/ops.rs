use std::path::{Path, PathBuf};

use edge::EdgeShardRead as _;
use serde_json::Value;

use crate::error::{ApiError, Result};
use crate::handles;
use crate::json::{as_str, opt_str, parse_object, required};

/// Dispatch a JSON-in/JSON-out method call, with exclusive shard access for recovery.
pub(crate) fn call(method: &str, handle: isize, request_json: Option<&str>) -> Result<String> {
    match method {
        "unpack_snapshot" => unpack_snapshot(request_json),
        "update_from_snapshot" => update_from_snapshot(handle, request_json),
        _ => handles::with(handle, |shard| dispatch(method, shard, request_json)),
    }
}

/// Handle-bound methods running on `&edge::EdgeShard`. Each arm parses its
/// request, calls the engine, and builds the response string; empty responses
/// mark calls with no meaningful output.
fn dispatch(method: &str, shard: &edge::EdgeShard, request_json: Option<&str>) -> Result<String> {
    match method {
        "flush" => {
            shard.flush().map_err(ApiError::from)?;
            Ok(String::new())
        }
        "optimize" => {
            let optimized = shard.optimize().map_err(ApiError::from)?;
            Ok(optimized.to_string())
        }
        "config" => Ok(json_text(super::config::edge_config_to_json(
            &shard.config(),
        ))?),
        "set_hnsw_config" => {
            let request = body(request_json, method)?;
            let hnsw = super::config::parse_hnsw_config(&request)?;
            shard.set_hnsw_config(hnsw).map_err(ApiError::from)?;
            Ok(String::new())
        }
        "set_vector_hnsw_config" => {
            let request = body(request_json, method)?;
            let ctx = "vector hnsw request";
            let name = as_str(required(&request, "VectorName", ctx)?, ctx, "VectorName")?;
            let hnsw = super::config::parse_hnsw_config(required(&request, "Hnsw", ctx)?)?;
            shard
                .set_vector_hnsw_config(name, hnsw)
                .map_err(ApiError::from)?;
            Ok(String::new())
        }
        "set_optimizers_config" => {
            let request = body(request_json, method)?;
            let optimizers = super::config::parse_optimizers_config(&request)?;
            shard
                .set_optimizers_config(optimizers)
                .map_err(ApiError::from)?;
            Ok(String::new())
        }
        "snapshot_manifest" => {
            let manifest = shard.snapshot_manifest().map_err(ApiError::from)?;
            serde_json::to_string(&manifest).map_err(|err| {
                ApiError::operation_error(format!(
                    "failed to serialize snapshot manifest: {err}"
                ))
            })
        }
        "update" => {
            let request = body(request_json, method)?;
            let operation = super::update::parse_update_operation(&request)?;
            shard.update(operation).map_err(ApiError::from)?;
            Ok(String::new())
        }
        "search" => {
            let request = body(request_json, method)?;
            let search = super::query::parse_search_request(&request)?;
            let hits = shard.search(search).map_err(ApiError::from)?;
            Ok(json_text(super::query::scored_list_to_json(hits))?)
        }
        "query" => {
            let request = body(request_json, method)?;
            let query = super::query::parse_query_request(&request)?;
            let hits = shard.query(query).map_err(ApiError::from)?;
            Ok(json_text(super::query::scored_list_to_json(hits))?)
        }
        "query_batch" => {
            let request = body(request_json, method)?;
            let batch = super::query::parse_query_batch_request(&request)?;
            let batches = shard.query_batch(batch).map_err(ApiError::from)?;
            Ok(json_text(super::query::batch_to_json(batches))?)
        }
        "query_groups" => {
            let request = body(request_json, method)?;
            let groups = super::query::parse_group_request(&request)?;
            let groups = shard.query_groups(groups).map_err(ApiError::from)?;
            Ok(json_text(super::query::groups_to_json(groups))?)
        }
        "scroll" => {
            let request = body(request_json, method)?;
            let scroll = super::query::parse_scroll_request(&request)?;
            let (records, next) = if scroll.limit == Some(0) && scroll.order_by.is_none() {
                // The engine fetches one lookahead record even for a zero-sized page.
                // Returning its ID as the next offset would never advance pagination.
                (Vec::new(), None)
            } else {
                shard.scroll(scroll).map_err(ApiError::from)?
            };
            Ok(json_text(super::query::scroll_to_json(records, next))?)
        }
        "retrieve" => {
            let request = body(request_json, method)?;
            let retrieve = super::query::parse_retrieve_request(&request)?;
            let records = shard.retrieve(retrieve).map_err(ApiError::from)?;
            Ok(json_text(super::query::retrieve_to_json(records))?)
        }
        "count" => {
            let request = body(request_json, method)?;
            let count = super::query::parse_count_request(&request)?;
            let total = shard.count(count).map_err(ApiError::from)?;
            Ok(total.to_string())
        }
        "facet" => {
            let request = body(request_json, method)?;
            let facet = super::query::parse_facet_request(&request)?;
            let response = shard.facet(facet).map_err(ApiError::from)?;
            Ok(json_text(super::query::facet_to_json(response))?)
        }
        "info" => {
            let info = shard.info().map_err(ApiError::from)?;
            Ok(json_text(super::query::shard_info_to_json(info))?)
        }
        "search_matrix" => {
            let request = body(request_json, method)?;
            let matrix = super::query::parse_matrix_request(&request)?;
            let response = shard.search_matrix(matrix).map_err(ApiError::from)?;
            Ok(json_text(super::query::matrix_to_json(response))?)
        }
        unknown => Err(ApiError::invalid_argument(format!(
            "unknown method {unknown:?}"
        ))),
    }
}

/// Render a response document to the string crossing the C boundary.
/// Serialization of an assembled `Value` cannot fail; a failure here would be
/// an engine bug rather than host input, so it travels as `OperationError`.
fn json_text(value: Value) -> Result<String> {
    serde_json::to_string(&value)
        .map_err(|err| ApiError::operation_error(format!("failed to serialize response: {err}")))
}

/// Parse the request body of a method that requires one. A missing body and a
/// malformed document are both host input errors.
fn body(request_json: Option<&str>, method: &str) -> Result<Value> {
    match request_json {
        None => Err(ApiError::invalid_argument(format!(
            "{method} requires a request body"
        ))),
        Some(raw) => parse_object(raw, method),
    }
}

/// Unpack a snapshot archive into a directory. Process-wide: takes no handle
/// and never touches the registry.
fn unpack_snapshot(request_json: Option<&str>) -> Result<String> {
    let request = body(request_json, "unpack_snapshot")?;
    let ctx = "unpack request";
    let snapshot = as_str(required(&request, "SnapshotPath", ctx)?, ctx, "SnapshotPath")?;
    let target = as_str(required(&request, "TargetPath", ctx)?, ctx, "TargetPath")?;
    edge::EdgeShard::unpack_snapshot(Path::new(snapshot), Path::new(target))
        .map_err(ApiError::from)?;
    Ok(String::new())
}

/// Unpack and validate before dropping the live engine. Once the directory
/// starts changing, a failed recovery must leave the slot closed.
fn update_from_snapshot(handle: isize, request_json: Option<&str>) -> Result<String> {
    handles::recover(handle, |slot| {
        let request = body(request_json, "update_from_snapshot")?;
        let ctx = "snapshot request";
        let snapshot = PathBuf::from(as_str(required(&request, "Path", ctx)?, ctx, "Path")?);
        let tmp = opt_str(&request, ctx, "TmpDir")?
            .map(PathBuf::from)
            .or_else(|| snapshot.parent().map(Path::to_path_buf))
            .unwrap_or_else(std::env::temp_dir);
        let tmp = if tmp.as_os_str().is_empty() {
            Path::new(".")
        } else {
            &tmp
        };
        let unpack_dir = tempfile::Builder::new()
            .prefix("qdrant-edge-unpack-")
            .tempdir_in(tmp)
            .map_err(|err| ApiError::operation_error(format!("failed to create snapshot unpack dir: {err}")))?;
        let unpack_path = unpack_dir.path();
        edge::EdgeShard::unpack_snapshot(&snapshot, unpack_path).map_err(ApiError::from)?;
        let manifest = edge::internal::SnapshotManifest::load_from_snapshot(unpack_path, None)
            .map_err(ApiError::from)?;

        let shard = slot.as_ref().ok_or_else(ApiError::shard_closed)?;
        let shard_path = shard.path().to_path_buf();
        let fresh = if manifest.is_empty() {
            let config = edge::EdgeConfig::load(unpack_path)
                .transpose()
                .map_err(ApiError::from)?;
            drop(slot.take());
            restore_full_snapshot(unpack_path, &shard_path, config)?
        } else {
            let current = shard.snapshot_manifest().map_err(ApiError::from)?;
            drop(slot.take());
            edge::EdgeShard::recover_partial_snapshot(&shard_path, &current, unpack_path, &manifest)
                .map_err(ApiError::from)?
        };
        *slot = Some(fresh);
        Ok(String::new())
    })
}

fn restore_full_snapshot(
    unpack_path: &Path,
    shard_path: &Path,
    config: Option<edge::EdgeConfig>,
) -> Result<edge::EdgeShard> {
    shard::files::clear_data(shard_path)
        .map_err(|err| ApiError::operation_error(format!("failed to clear shard data: {err}")))?;
    shard::files::move_data(unpack_path, shard_path)
        .map_err(|err| ApiError::operation_error(format!("failed to move snapshot data into place: {err}")))?;

    if let Some(config) = config {
        config.save(shard_path).map_err(ApiError::from)?;
    } else {
        // Server snapshots have no Edge config. Let the engine infer it from
        // the restored segments, independently of the replaced shard's config.
        match std::fs::remove_file(shard_path.join("edge_config.json")) {
            Ok(()) => {}
            Err(err) if err.kind() == std::io::ErrorKind::NotFound => {}
            Err(err) => {
                return Err(ApiError::operation_error(format!("failed to remove previous shard config: {err}")));
            }
        }
    }
    edge::EdgeShard::load(shard_path, None).map_err(ApiError::from)
}
