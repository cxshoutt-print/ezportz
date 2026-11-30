# Foxhound / PortWatch Workbench UI

This native WinForms launcher lives beside the upstream launcher. It does not modify the renderer, inject an overlay, or replace the normal runtime/profile. The controller owns all managed tasks and their durable receipts. Closing the UI leaves those tasks running.

## Build and entry points

Compile WorkbenchLauncher.cs, PortWatchClient.cs, PortWatchBrowserBridge.cs and LocalProgress.cs together with the Windows .NET Framework C# 5 compiler.

Required references:

- System.dll
- System.Core.dll
- System.Windows.Forms.dll
- System.Drawing.dll
- System.Web.Extensions.dll

Entry point: PortWatchWorkbench.WorkbenchProgram.

Run with an explicit absolute configuration path:

    FoxhoundWorkbench.exe --config <absolute workbench.config.json>

The default is workbench.config.json beside the executable. The source contains a UTF-8 BOM; /codepage:65001 can also be specified. WebView2 is reflection-loaded only when the user opens the official connection window, so the base launcher has no SDK reference or install step.

For headless contract verification:

    FoxhoundWorkbench.exe --self-test-output <absolute report.json>

This path runs before any Forms, controller, browser or network initialization. Exit 0 means all checks passed and the result file was written. Exit 1 means a check failed; exit 2 means the result file could not be written. The JSON reports the actual counts, names and failures. A successful compile alone is not evidence of a passed check or a visually verified UI.

## Layout and visual intent

The shell uses original vector artwork: an indigo gradient, an orange-to-pink sunset, dark palm silhouettes, cyan measurement accents and a vertical pink telemetry accent. It contains no game artwork.

- Overview: session controls, built-in telemetry, numeric local goal credit plus separate official upstream / eligible leader cards, publication/fetch timestamps, refresh and official Lab connection.
- Live telemetry: the same native panel beside a larger color-coded rolling port log.
- Benchmarks: real controller history, explicit Lab profile selection and an operator protocol checkbox.
- Submission outbox: durable queue state, authenticated official-Lab connection, auto-submit intent and actual acceptance/uncertainty status.
- Toolkit: cards fetched from the official tracker, with GitHub documentation links and the fixed controller's inventory/census actions.
- Pin telemetry: a separate native topmost window. It can sit beside the game without an injected overlay. Closing it does not close the main launcher or game.

The main window remains open after Play. The UI follows the same controller status in its main and pinned panels. Short windows scroll the dense telemetry section rather than inventing a different measurement view.

## Telemetry contract

The UI reads the status file every second. An active controller is expected to heartbeat approximately every second and refresh telemetry approximately every two seconds. Metric claims expire after five seconds, or if the reported time is unexpectedly in the future. A managed game must also be positively owned before live FPS/sensors are shown.

A known idle state is reconciled through the controller's read-only status action every four seconds, only when no unresolved task is pending. This updates the controller's verified ownership state; it does not manufacture a metric sample. Active sessions use their existing heartbeat.

Unknown/null measurements show N/A. Zero is displayed only when an actual numeric zero was reported.

| Field | Meaning |
|---|---|
| nativeFps | Native rendered FPS, as reported by the controller; never inferred from generated output. |
| vendorShownFps | Vendor-reported displayed frame rate, based on the actual interval counters. |
| fgStatus | Actual frame-generation state, separate from the requested profile. |
| p99FrameMs | Latest reported P99 frame time, when available. |
| onePercentLowFps | A genuine per-frame-derived 1% low, otherwise null. No value is derived from report percentiles. |
| frameTimesMs | Rolling per-report medians. The graph is labeled “Frame time · 1s medians”, not per-frame timing. |
| effectiveProfile | Optional controller-confirmed effective resolution/DLSS details. Requested settings never fill missing live dimensions. |

The 120 FPS progress bar explicitly uses native FPS. Displayed vendor FPS is prominent and separate. PortWatch scores are neither calculated from these rates nor assigned to the current local commit.

gfxMetrics accepts nullable gpuName, gpuLoadPercent, gpuTemperatureC, gpuHotspotC, powerW, gpuClockMhz, vramUsedMiB, vramTotalMiB, cpuName, cpuLoadPercent, cpuTemperatureC, cpuClockMhz, ramUsedMiB, ramTotalMiB, drawsPerFrame, and logicalCpuPercent[].

Logical CPU indices remain in place if a sensor slot is missing or invalid. Missing slots draw an empty unavailable bar, not another CPU's measurement. Memory labels convert the supplied MiB values to GiB for display.

## Configuration

Configuration schema 1 accepts property names without regard to case. schemaVersion is accepted as an alias for schema.

Required absolute paths:

- controllerPath: the fixed existing PowerShell script.
- statusPath: controller-written status JSON.
- stateRoot: durable requests, results and outbox.
- repositoryRoot: the workbench checkout.

Additional fields:

- candidatePath, candidateSha256, upstreamCommit.
- candidateRuntimeFiles: optional array of `{relativePath, sha256, size}` pins for the initially configured runtime. Allowed names are victory.exe, victory.pdb, D3D12\\D3D12Core.dll and D3D12\\LICENSE.txt. A local D3D12 folder requires both SDK pins; an empty array is correct when no local SDK is used.
- cargoPath, cargoSha256 and rustToolchainBin: the actual installed Windows x64 host Cargo/compiler bin directory used by Build Candidate. No toolchain is installed or downloaded.
- localRepository: exact owner/name of the independently verified local fork, or empty. The legacy portWatchLocalRepository alias is accepted only when the canonical key is absent.
- upstreamRepository: defaults to readmet3xt-lab/foxhound. The legacy portWatchUpstreamRepository alias is accepted only when the canonical key is absent.
- localProgressInputPath and localProgressEvidenceRoots: optional automatic five-second background evidence evaluation.
- localProgressSubjectPath: immutable current/recorded subject sidecar for exact runtime/profile/hardware binding.
- localProgressPath: optional precomputed-snapshot fallback when automatic input evaluation is not configured.
- profileProofRoot: used to verify a recorded closure reconciliation against its exact run-specific profile receipt.
- webView2SdkDirectory and webView2UserDataDirectory.
- webView2CoreSha256, webView2WinFormsSha256, webView2LoaderSha256.

Private backend paths can coexist in the configuration. The UI does not display or pass them as free-form shell text.

A missing configuration leaves the launcher usable for explanation and public PortWatch data; controller actions remain disabled. Reconcile reloads a previously invalid configuration and reports any remaining error.

## Controller request and receipt contract

The UI uses ProcessStartInfo with UseShellExecute=false and the fixed Windows PowerShell executable:

    powershell.exe -NoProfile -File <configured controllerPath>
      -Action <fixed action>
      -RequestPath <stateRoot>\requests\<requestId>.json
      -ConfigPath <fixed absolute config path>

Arguments use Windows argv quoting, including quotes and trailing backslashes. No free-form shell, command concatenation, arbitrary download or tool execution is exposed.

Actions are play, stop, warm, build, benchmark, submit, cancel, status, inventory and census. The controller's allowedActions, ownership, stop/cancel gates and mutex remain authoritative. Stop/Cancel can remain available through a different pending request only when the fresh controller explicitly allows them.

Each request is created atomically and contains:

    {
      "schemaVersion": 1,
      "requestId": "<32 lower-case GUID hex characters>",
      "createdUtc": "<ISO8601 UTC>",
      "action": "<fixed action>",
      "profile": {
        "id": "<preset or custom>",
        "label": "<selected profile label>",
        "console": "series-s or series-x",
        "outputWidth": 1920,
        "outputHeight": 1080,
        "renderWidth": 960,
        "renderHeight": 540,
        "dlssMode": "performance, balanced, quality or off",
        "frameGenerationEnabled": true,
        "frameGenerationMultiplier": 2,
        "frameCap": 120,
        "labProtocolVerified": false
      },
      "autoSubmit": true,
      "outboxId": null
    }

These are requested settings. The controller validates all combinations and separately records actual effective settings.

Per-request acknowledgements are read from:

    <stateRoot>\requests\<requestId>.receipt.json

The receipt has schemaVersion, requestId, action, state, message, error, accepted, completed, updatedUtc, runId and artifactPath. Both request ID and action must match before the UI accepts it. A Stop/Status receipt does not replace the active run's request ID in the main status file.

A process exit is not treated as successful task completion or proof that a game stopped. The controller may remain alive independently of the launcher. An unanswered mutating action remains unresolved. A later successful explicit status reconciliation can refresh the controller-authorized action state; a timer alone never turns unknown ownership into idle.

### Renderer build and immutable selection

The `build` request has no new UI fields. It invokes the official host `dist` profile with two jobs, the user/source path remaps, and x86-64-v3 CPU code generation. `CARGO_ENCODED_RUSTFLAGS` preserves paths containing spaces. Inherited Cargo profile overrides and competing top-level Rust flags/wrappers are cleared. There is no explicit cross-compilation `--target`.

`result.json.buildCache` records the reusable target path, its complete 64-character identity/hash and whether it already existed. Its path is `stateRoot\build-cache\<first-20-hex-of-identity>\target` to reduce MSVC output-path length. The existing identity.json must still hash to the complete key; a same-prefix/different-key collision fails without adopting or changing that cache. The identity includes repository and compiler/toolchain hashes and the effective fixed build flags, but excludes commit/run ID. `buildSourceBefore` / `buildSourceAfter` and `buildSourceUnchanged` separately certify the source used in the current build.

`buildArtifactProof` contains the current log hash, matching artifact line and Cargo record. Exit0, an old file or a timestamp alone cannot qualify a candidate. The current log must report the exact apps/victory binary target, non-test optimized profile, expected dist executable, optional PDB and successful build completion. Cargo's current `fresh: true` record is valid dependency-reuse evidence.

`builtCandidate` is initially staged and does not imply selection. A promoted selection points to `runs\<runId>\candidate\victory.exe` and includes `buildRunId`, `buildCacheKey`, `artifactManifestPath`, `artifactManifestSha256`, and `runtimeFiles` in addition to the existing executable/source fields. Its manifest binds the source, run, current Cargo proof and copied file hashes. Later builds can change the cache without changing previous candidate snapshots.

The controller checks the paired manifest and file pins again before play/warm and before inheriting any SDK companions. Existing configured candidates without a build manifest remain supported through their executable pin and optional explicit `candidateRuntimeFiles`. PDBs come only from the current Cargo artifact. A qualified local D3D12 SDK pair is copied; Streamline remains external.

Only a successful owned build with a drained root/job, unchanged build source, preserved normal files and no pending cancellation may atomically replace selected-candidate.json. `candidatePromoted: true` records that replacement. The final cancellation read precedes this atomic replacement; requests after completed selection cannot retroactively cancel it. Failed/unselected snapshots remain evidence and do not change the previous selection. Auto-submit qualification is attempted only after actual promotion.

## Requested profiles

| ID | Title preset / output request | Upscaling / FG | Cap request |
|---|---|---|---|
| performance | Series S / 1920×1080 | DLSS Performance / 2× | 120 |
| balanced | Series X / 2560×1440 | DLSS Balanced / 2× | 120 |
| native | Series S / 1920×1080 | FG off / title upscaling | 120 |
| portwatch-lab | Series X / 3840×2160, requested render 2560×1440 | DLSS Quality / FG off | 0 |
| custom | Explicit editable fields | Explicit editable fields | 0, 30, 40, 60, 90 or 120 |

The native ID is retained for the controller contract, but the UI labels it “FG off / title upscaling.” Disabling DLSS does not prove native-resolution title rendering, so its requested render dimensions are null.

Cap 0 clears the runtime cap override. The title may still enforce its own limit.

The Lab checkbox is operator confirmation only. It cannot certify actual dimensions, FG state, a prescribed benchmark or a PortWatch report. The backend can keep Lab qualification disabled until the real protocol is configured and verified.

## PortWatch scores and toolkit

The adapter owns public GETs, conditional caching, backoff and the homepage's ranking eligibility rules. The UI fetches off the UI thread and does not block painting while waiting for a service.

A local fork with no matched published community score shows “published rating pending.” Its numeric LOCAL GOAL SCORE is a separately labeled evidence-based lower bound, never an inherited official score. Missing local evidence displays0 verified credit loaded, not a measured0FPS. Upstream/leader percentages are actual eligible published values. A below-threshold published result can be labeled unranked but does not become the leader. Publication, last successful fetch and current check times remain distinct.

Toolkit cards use the official tracker tools[] entries. Their name, kind, description, stars, forks and last push come from the adapter. Open source/docs permits only HTTPS GitHub or the official PortWatch host. The fixed inventory/census buttons are disabled unless the controller explicitly supports them. Nothing auto-installs or runs a downloaded tool.

## Nomination and durable outbox

Automatic submission is initialized on because the user explicitly requested it. The user can pause it at any time. The browser opens only through the explicit official-Lab connection button. Normal OAuth, account level/trust requirements and the service's rules remain in force.

A submission can proceed only when all of these observations agree:

1. The fresh controller outbox marks the item eligible and supplies its exact artifact path and payloadSha256.
2. The artifact is inside this workbench's state folder.
3. The adapter validates the versioned outbox and exact payload hash, discards stored verification, and performs a fresh public GitHub repository check.
4. After that asynchronous check, the current controller status still qualifies the same path and payload hash.
5. The immutable verified draft is handed to the official-origin bridge with auto-submit enabled.
6. The bridge rechecks actual origin, account state and its service eligibility before a single normal request.

Only one nomination is held in the browser at a time. Pre-attempt verification failures use bounded retries. An existing durable .attempt.json or .result.json is a permanent automatic replay barrier. An unknown response remains uncertain; neither the UI nor a process exit can turn it into submitted.

The fallback opens the official browser and keeps the item queued. There is no spoofed Origin, copied cookie, embedded secret or bypass. Nominating a repository is distinct from submitting a qualified Lab FPS report or receiving a score.

## Verification gates

The nine built-in headless UI checks are:

- nullable_native_and_vendor_fps_are_independent
- freshness_expires_and_future_time_does_not_claim_live
- unknown_logical_cpu_values_keep_their_indices
- controller_receipt_requires_exact_request_and_action
- argv_quotes_and_trailing_backslashes_round_trip
- stale_or_owned_session_blocks_new_exclusive_work
- controller_authorized_stop_cancel_survive_pending_request
- effective_resolution_and_upscaling_are_not_inferred
- local_goal_credit_requires_current_runtime_subject

Source review and these checks do not substitute for the actual WinForms visual and controller-boundary checks. The operator/root verification should capture:

- Main dashboard at the real display's DPI/working area: no clipped actions, readable telemetry and original vector theme.
- Idle status remains usable after at least 12 seconds; no live FPS appears while idle.
- Stale telemetry loses live metrics after five seconds.
- Actual toolkit/public rank data loads; local goal credit and pending/actual community rating remain clearly distinct.
- Updating the qualified local input changes the numeric card through the five-second background evaluator without restarting the UI.
- The pinned panel follows the same real status and closes independently.
- A controller request/receipt crosses the exact command boundary with the intended profile.
- Closing/reopening the launcher leaves the managed session alive and reconciles ownership.
- Submission remains queued when signed out or below the official service gate; an uncertain receipt is never retried.

## Local goal score binding

The local model is workbench-local-v1:

    local goal score = 10 R + 30 C + 60 F

R is the fraction of five verified readiness groups: UI, telemetry, owned lifecycle, private warm completion, and public data/toolkit. C is the contiguous fraction of five observed milestones: runtime launched, visible game output, real 3D world, character/camera control, and at least 60 seconds of validated gameplay. F is qualified native gameplay FPS divided by120, capped at1.

Native performance receives no credit without an identity-matched, closed interval following verified world/control and a verified effective graphics profile. Generated display FPS, loading screens and unqualified live counters are excluded. The local model is not PortWatch's ranking formula and its percentage is not competitively comparable to the official leader's percentage.

For automatic updates, configure localProgressInputPath and localProgressEvidenceRoots. The launcher reevaluates the real evidence through LocalProgressCalculator every five seconds on a background thread, without spawning an updater process. It does not infer observations from telemetry or award its own test proof. Changes to qualified inputs/proof components appear without restarting the launcher.

localProgressSubjectPath names the immutable subject sidecar bound to the controller run, native process lifetime, runtime SHA, commit, profile SHA and hardware. Active legacy controllers can be matched through their exact run receipt; recorded subjects need positive original closure/preservation or the separately hash-bound reconciliation proof. A matching commit alone never substitutes for an executable identity.

Without input evaluation configured, embedded status.localProgress is used, followed by optional localProgressPath as a calculated-snapshot fallback. An input-evaluation failure clears admitted credit instead of resurrecting an older snapshot. Numeric0 means no verified credit loaded; it is not a measured0FPS or a community rating.

The card shows readiness/game/native credit, evidence coverage and an “evidence checked” time. Hovering shows actual observation times, qualified-window end, missing evidence and the full subject. Calculation time is not a new gameplay observation.

The included Update-LocalProgress.ps1 is an optional hash-pinned offline artifact writer. It never writes shared controller status, launches a game or submits a score. Automatic in-app updates do not depend on running that script manually.

