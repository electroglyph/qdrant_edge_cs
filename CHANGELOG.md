# Changelog

## 0.17.1

- Reissued the managed package and matching native bridge as 0.17.1.
  The embedded engine and public API are unchanged from 0.17.0.

## 0.17.0

- Updated the embedded Qdrant Edge engine to `bcce9fb9` on Qdrant's `dev`
  branch, after Edge 0.10.0. Use the matching 0.17.0 native bridge.
- Dense vector fields now support `VectorStorageDatatype.Turbo1` and
  `Turbo2`. Existing datatype numbers are unchanged. `CreateSparseVector`
  now rejects Turbo storage before calling the engine.
- Fusion and formula queries now exclude hits equal to `ScoreThreshold`.
- The engine can run query leaves in parallel and reduces allocations for
  exact counts and record retrieval.
- Native tests clean up temporary shard files after each test.

## 0.16.1

- Linux x64 and ARM64 packages target glibc 2.28. Release builds check
  symbol versions and load each library in the build container.
- Windows x64 and ARM64 packages link the MSVC runtime statically.
  The embedded Qdrant engine remains at v1.21.0.

## 0.16.0

- Updated the embedded Qdrant engine to v1.21.0 (`59dc45d1`). Pair this
  managed package with the 0.16.0 native bridge.
- Set `QueryRequest.WithPrefetchScores` to read each hit's scores before
  fusion or rescoring through `ScoredPoint.Prefetch`.
- Snapshot manifest JSON now groups segment entries under `segments`.
- Sparse vector fields now reject Turbo4, Turbo8 and Turbo16 storage.

## 0.15.0

- Upgraded the embedded Qdrant engine from v1.20.2 to v1.20.3
  (`0e7061a7`). Use the 0.15.0 native bridge with this managed package.
- `Fusion.Dbsf(weights)` now weights normalized scores in prefetch order.
  `Fusion.Dbsf()` still gives each source equal weight.
- `SearchParams.MaxSparseDims` enables approximate sparse search by keeping
  the dimensions with the largest absolute query weights. It must be positive
  and cannot be combined with `Exact = true`.
- `HnswIndexConfig` now exposes `IndexingAlgorithm` and `IndexingEffort`.
  **Breaking change** — `EfConstruct` changed from `ulong` to `ulong?`.
  Recompile callers and handle null when reading the property. When omitted,
  the engine derives the value from effort. The default remains 100.

## 0.14.2

- `EdgeShard.UnpackSnapshot` now returns successfully when the native engine
  extracts a valid archive. The restored shard can be opened with `Load`.
- Filter and formula validation checks depth during traversal so cyclic
  inputs fail without overflowing the stack. Formula validation stops as
  soon as the node limit is exceeded.
- Managed validation rejects duplicate sparse indices, non-finite numeric
  range bounds and non-finite scroll cursors. Field-ordered scrolling
  rejects point offsets. Use `OrderBy.StartFrom` to resume.
- The unnamed vector accepts HNSW settings during direct validation.
  Configuration checks reject missing vector maps, missing sparse or
  quantization settings, and names shared by dense and sparse vectors.
  Scalar quantiles must be finite and between 0.5 and 1.0 inclusive.

## 0.14.1

- Deep prefetch chains can contain deep filters without exceeding the JSON
  limit. The managed serializer and C ABI allow up to 512 JSON containers.
- The C ABI now includes nested filter wrappers inside formula conditions
  when enforcing formula size and depth, matching managed validation.

## 0.14.0

- Snapshot recovery waits for active calls and closes the old engine before
  replacing files. Full recovery uses the snapshot's configuration or infers
  it from its segments. A failure during replacement reports the error and
  closes the shard. Archive validation failures keep the shard loaded.
- Valid deep query trees reach the engine. Prefetch validation now matches
  the engine's 64-stage limit. The C ABI rejects non-object request bodies,
  initializes outputs, and clears stale errors on success.
- Loading with a config creates a missing directory. Relative shard paths
  stay anchored to the directory they were opened from, and managed paths
  containing a null character are rejected before marshalling.
- A zero-sized scroll page has no continuation offset.
- Native library discovery supports both the RID directory and the native
  library beside the assembly or app. The loader reuses the resolved handle.

## 0.13.0

Engine bump: `third_party/qdrant` `222b2e44` (v1.20.0) → `23065a0b`
(v1.20.2). The `qdrant-edge-cabi` bridge builds unchanged against the new
engine (no FFI surface change); its pin comment moves and `Cargo.lock` is
regenerated for the new tree — notably `qdrant-rust-stemmers` 1.2.2 → 1.2.3,
which carries the Greek stemmer panic fix below.

- Regression pins for upstream v1.20.1/v1.20.2 fixes: Euclid recommend
  with `BestScore` applies `ScoreThreshold` in the correct direction,
  group-by still returns valid groups past object-valued group keys, the
  Greek Snowball stemmer indexes without panicking, and
  `geo_distance` over multi-point geo payloads uses the nearest point.

## 0.12.0

Managed binding targets .NET 11 only (`net11.0`, C# 15 via
`<LangVersion>latest</LangVersion>`); .NET 10 consumers must stay on
`0.11.x`. The native `qdrant-edge-cabi` bridge is unchanged — it rides
the `0.12.0` release line so the binding and the bridge stay in lockstep
(`NativeLoader.ExpectedVersion`, `Cargo.toml`, `Cargo.lock`).

- CI publishes with .NET 11 SDK (`setup-dotnet 11.0.x`); every project
  targets `net11.0` and the solution builds with zero warnings.
- Modernize to current C#: primary-constructor exceptions, constant and
  relational patterns (`is 0`, `is < 0.0`, `is -1`), list patterns
  (`is []`), `!IsFinite` checks, target-typed `new`, a
  `System.Runtime.InteropServices` global using, and interpolated
  `$"{Guid.NewGuid():N}"` temp paths. `closed`/`union` hierarchies were
  evaluated and rejected: the DTO shapes mirror the engine FFI contract
  and the suite pins open-hierarchy fallbacks.
- Remove the dead `EdgeShard.CreateCore` `configJsonRequired` parameter
  (always `true`, unused in the body).
- Docs: TFM/SDK references updated to .NET 11; snippets use the same
  interpolation and collection-expression idioms as the code.

## 0.11.0

Engine bump: `third_party/qdrant` `016542aa` (v1.19.2) → `222b2e44`
(v1.20.0). Upstream `qdrant-edge-ffi` stays `0.8.0`; the C# binding and the
`qdrant-edge-cabi` bridge bump to `0.11.0`.

- Add `EdgeConfig.WalEnabled` (null means enabled). WAL-less shards are
  durable only after `Flush()`; loading with a different value fails.
  Regression pins: WAL-less create/flush/reload round-trip and
  mismatch-on-load failure.
- Add per-element `Nested` to all eight payload index params. The field must
  sit inside the array elements (e.g. `offers[].price` with `nested: "offers"`).
  Invalid paths fail with invalid-argument without aborting the shard.
- Add BM25 text ranking: `TextIndexParams.Scoring` (`TextScoringType.Bm25`)
  plus `ScoringQuery.CreateText(field, query, scoring?)` with
  `TextQueryScoring.Bm25(Bm25Params{K, B})`. `K` must be finite and
  non-negative; `B` must be finite in `[0, 1]`.
- Add `TokenizerType.Code` for identifier splitting.
- Add `VectorStorageDatatype.Turbo8`/`Turbo16` and
  `TurboQuantBitSize.Bits8`.
- Native bridge accepts and echoes the new shapes; unknown datatypes,
  tokenizers, scoring types, and malformed `Nested`/`Bm25Params` fail with
  invalid-argument. `ScoredPoint.location` from the engine is discarded on
  conversion (payload-by-location perf change, no surface change).

## 0.10.1

- Native library lookup probes `runtimes/<rid>/native` beside `Qdrant.Edge.dll`
  before falling back to `AppContext.BaseDirectory`. The base directory is the
  host process's directory, so a library loaded into another host (a plugin)
  previously failed to find its own native engine.

## 0.10.0

- Ship prebuilt native engines for all six RIDs as NuGet `runtimes/` assets, built in CI (`build-native` matrix) — consumers no longer need a Rust toolchain.
- Publish to nuget.org via trusted publishing (`VersionPrefix` bump to release); shared build settings in `Directory.Build.props`.
- ONNX semantic-search examples run on a proper `"text"` named vector field end to end.
- Docs: every cross-page reference is a link, each guide links back to the index, snapshot-recovery semantics corrected to match the C ABI.

## 0.9.0

Validation and lifecycle fixes across the managed binding and the native
C ABI. The underlying engine (third-party Qdrant) is unchanged.

- Fix shard dispose leaking the native handle; flush errors during unload now surface instead of being swallowed.
- Align prefetch depth counting with the native parser so valid 65-deep chains validate.
- Align filter depth counting with the native parser so valid 64-deep filters validate.
- Reject empty and oversized dense vectors at the boundary and in native parsing with invalid-argument.
- Validate every request and the optimizer config on the managed side before calling native.
- Serialize requests with a high-depth JSON context and map serializer failures to invalid-argument.
- Release the handler registry lock before running engine work so shards no longer serialize on one mutex.
- Recount formula size and depth natively instead of trusting client counters.
