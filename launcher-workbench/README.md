# Foxhound / PortWatch Workbench

A native Windows launcher for an isolated Foxhound candidate, with a built-in telemetry panel, a separate pinned panel, published PortWatch data, and a durable nomination outbox.

Project fork: [cxshoutt-print/ezportz](https://github.com/cxshoutt-print/ezportz), based on [readmet3xt-lab/foxhound](https://github.com/readmet3xt-lab/foxhound). Configure your own exact fork identity if you publish a different derivative.

The visual theme uses original vector palms and a Miami-dusk palette. No game artwork or injected game overlay is required.

**120 FPS is the engineering target, not a measured result promised by this launcher.** Loading-screen counters and generated frames are not evidence of qualified native gameplay at 120 FPS.

## What it does

- Play the selected candidate with editable profiles; the initial request is Series S / 1080p / DLSS Performance / supported 2× frame generation / cap120.
- Stop the exact controller-owned session, warm previously used pipelines, or build an isolated candidate with the existing toolchain.
- Keep native FPS and vendor-displayed FPS separate, alongside real nullable GPU/CPU/memory sensors and a rolling port log.
- Plot one-second frame-time medians, with the reported P99 displayed separately.
- Show official PortWatch upstream/leader results without assigning an upstream score to a local fork.
- Keep local development/120-FPS evidence distinct from an official community rating.
- Queue eligible repository nominations through the normal official Lab authentication and service gates.
- List the official toolkit and run the fixed controller's read-only inventory/cache-census actions.
- Keep the managed game/controller running when the launcher window closes.

## Build the launcher

Use Windows PowerShell 5.1 and an already-installed .NET Framework compiler supporting C# 5. Git must be on PATH for controller source checks and renderer builds. The script uses the existing Framework64 compiler when available and falls back to the installed Framework compiler. It does not install a compiler, Rust, Windows SDK, graphics driver, game data or WebView2.

From the repository root:

    powershell.exe -NoProfile -File .\launcher-workbench\Build-Workbench.ps1

To choose a different output folder:

    powershell.exe -NoProfile -File .\launcher-workbench\Build-Workbench.ps1 -OutputRoot C:\workbench-builds

The output folder must be outside the source repository. The default is the current user's LocalApplicationData\FoxhoundWorkbench\builds folder.

Each fresh build directory contains:

- app\FoxhoundWorkbench.exe and the adjacent controller/helper sources.
- compiler stdout/stderr and exact process-identity/exit records.
- source-manifest.json and source-pins.json.
- ui-contract-checks.json with actual named results.
- build-receipt.json with source, executable and compiler hashes.
- workbench.config.generated.json, a setup seed with the new bundle paths and helper-source pins filled in.

The script holds source files against mutation, checks PowerShell syntax, compiles the actual UI and runs its nine headless UI contract checks. It uses the shared runtime/build mutex and refuses to start while a runtime or renderer compiler is active. It never launches the interactive UI or game automatically.

A complete build receipt certifies that build and those contract checks. It does not certify a game session, visual layout at every DPI, a graphics profile, an external submission or a performance gain.

Manual compile references and the complete controller/UI schema are in [UI-CONTRACT.md](UI-CONTRACT.md).

## Build the renderer candidate

The launcher's **Build Candidate** action uses the existing Windows x64 host toolchain and the upstream `dist` profile: fat LTO, one code-generation unit, and `target-cpu=x86-64-v3`. The two path remaps match the [pinned upstream build script](https://github.com/readmet3xt-lab/foxhound/blob/7281175102a5c5347380e3fb550962dfe6b73986/scripts/build-launcher.ps1); the [profile is defined in Cargo.toml](https://github.com/readmet3xt-lab/foxhound/blob/7281175102a5c5347380e3fb550962dfe6b73986/Cargo.toml). The configured machine must support that CPU target. The controller uses two build jobs and clears inherited profile/flag overrides before applying those flags.

Dependencies live in `stateRoot\build-cache\<first-20-hex-of-identity>\target`. The shorter directory component leaves room for MSVC's generated output paths. The complete 64-character identity is retained in receipts/manifests and checked against the existing cache; a different full identity with the same prefix is rejected. The identity covers the repository path, configured Cargo/Rust compiler and adjacent compiler DLL hashes, build profile and flags. It deliberately excludes the source commit and run ID, allowing Cargo to reuse valid dependencies across revisions. Cargo still checks changed inputs. A first `dist` build can take longer than a release build because of LTO; dependency reuse does not promise a particular build time or gameplay improvement.

The mutable cache is never the selected runtime. A successful owned build must emit the exact `victory` binary artifact and a successful `build-finished` record in its own Cargo JSON log. A legitimate `fresh: true` artifact is accepted; an executable left by an earlier build without the current artifact receipt is rejected. The controller copies the reported executable, and its PDB only when reported by that same artifact, into `runs\<runId>\candidate`. Those files and their manifest are hash-pinned, marked read-only, and never overwritten by later builds.

Selection occurs only after the owned root exits successfully, its job drains, source/normal-file preservation checks pass, and the final cancellation check passes. Failed, cancelled, timed-out, unclosed or changed-source builds retain the previous selection. A cancellation received before the final selection replacement is honored; a completed selection is already committed. Automatic nomination still follows the existing public-source and official service eligibility gates.

If the selected runtime uses a local Agility SDK, its `D3D12\D3D12Core.dll` and `D3D12\LICENSE.txt` need exact companion pins; both are copied into the new snapshot. Missing or inconsistent pins fail the build instead of silently switching runtime implementations. With no local D3D12 folder, the new snapshot keeps the Windows runtime path. NVIDIA Streamline remains in the independently configured `streamlineDir`.

Six focused build-contract fixtures exercise cache reuse, compiler/flag separation, current Cargo receipt requirements, immutable copies, failure/late-cancel selection, and companion/manifest pinning. Run them only after other managed games and builds have closed:

    powershell.exe -NoProfile -File .\launcher-workbench\tests\Test-WorkbenchBuild.ps1 -OutputRoot C:\workbench-checks

The fixtures parse and load the actual controller helpers, use private synthetic files and Cargo JSON, and write a named result receipt. They do not compile or launch native code. They are separate from the launcher's nine UI checks; a real renderer build is still needed to verify the installed toolchain boundary.

## Configure privately

Copy or edit the generated configuration outside the repository. The public [example](workbench.config.example.json) contains placeholders, empty hashes and no credentials or private machine paths. It is intentionally not ready to launch a game.

The required setup groups are:

| Group | Fields / purpose |
|---|---|
| Launcher/controller | Absolute controllerPath, stateRoot, statusPath and repositoryRoot. statusPath must be inside stateRoot. |
| Candidate | Existing candidatePath, its exact candidateSha256, candidateLabel and the matching candidateSourceRoot. Optional candidateRuntimeFiles supplies exact companion pins for an initial local D3D12 SDK. |
| Public repositories | localRepository is the actual owner/name of your independently published fork. The example points to cxshoutt-print/ezportz; change it for another fork, or leave it empty when unconfigured. upstreamRepository defaults to readmet3xt-lab/foxhound. |
| Runtime inputs | Existing gameExe, cacheDir, streamlineDir, and an audited environmentPath JSON with environmentSha256. |
| Isolated profiles | A reviewed profileHelperPath plus profileHelperSha256 and profileProofRoot. Its Prepare/Close actions must produce the preservation receipts expected by the controller. |
| Protected normal files | protectedFiles entries with actual paths and hashes. The placeholder deliberately blocks action until configured. |
| Existing renderer toolchain | cargoPath/cargoSha256 and rustToolchainBin. Cargo must be the actual cargo.exe in that installed compiler bin directory, not a rustup shim. Build Candidate uses these; nothing is installed automatically. |
| Runtime helper pins | ownedHelperSha256, telemetrySha256, portWatchClientSha256 and toolkitSha256; the launcher build script fills these from the copied source files. |
| Optional sensors | nvidiaSmiPath and an accurately identified cpuName. Unsupported/unavailable sensors stay N/A. |
| Optional embedded Lab | Verified WebView2 SDK directory, private browser-data directory, and three exact DLL hashes. |

The example uses canonical localRepository / upstreamRepository keys shared with the controller. The UI also accepts legacy portWatchLocalRepository / portWatchUpstreamRepository aliases when the canonical keys are absent. If both exist, canonical keys win.

The currently integrated isolated-profile helper is a separate prerequisite. This package does not copy a private profile, infer game paths, or silently replace that helper. Its contract is:

- Prepare receives a new run name and produces a settings receipt with Complete, CloneInputVerified, NormalProfileUnchanged, DataRoot and no Error.
- Close receives the same name after the owned process tree drains, then records Closed, NormalProfileUnchanged and no Error.
- The receipt lives under profileProofRoot as <name>-settings.json.
- The normal profile must remain preserved across preparation, execution and closure.

The runtime environment file is a reviewed JSON object of name/value strings. The controller pins its hash, clears inherited VICTORY_* variables, loads the reviewed base and applies the requested per-run settings. Do not fill this file with guesses or secrets.

To hash a specific existing file:

    Get-FileHash -Algorithm SHA256 -LiteralPath C:\path\to\file

Launch the UI after completing the applicable setup:

    C:\path\to\app\FoxhoundWorkbench.exe --config C:\path\to\private\workbench.config.json

Without usable runtime configuration, public PortWatch browsing can still work. A successful public-data fetch does not mean Play or Build Candidate is configured.

## Profiles and frame generation

The default performance profile requests DLSS Performance and 2× frame generation. A request is displayed separately from actual runtime FG state.

- Native FPS is the renderer's reported rate.
- Displayed FPS comes from actual vendor interval counters.
- “FG requested” is not “FG verified active.”
- Loading screens, transition screens and a live cap counter do not qualify a gameplay interval.
- The goal bar is a live indicator; gameplay qualification is separate.
- “FG off / title upscaling” does not claim that the title renders at the output resolution.
- A cap of zero removes the runtime override; the title can still impose its own cap.

The built-in telemetry and optional topmost native panel remain visible alongside the game. Missing temperatures, hotspot, power, clocks, 1% low or memory totals are N/A. The one-percent-low field is reserved for a genuine per-frame-derived measurement; it is never estimated from one-second median/P99 reports.

## Local progress and official PortWatch results

Local development evidence and the official PortWatch score answer different questions. The workbench does not inherit a community percentage from upstream or count loading-screen FPS as completed optimization.

The local model is workbench-local-v1:

    local goal score = 10 R + 30 C + 60 F

R is the fraction of five verified readiness groups: UI, telemetry, owned lifecycle, private warm completion, and public data/toolkit. C is the contiguous fraction of five observed milestones: runtime launched, visible game output, real 3D world, character/camera control, and at least 60 seconds of validated gameplay. F is qualified native gameplay FPS divided by120, capped at1.

Native performance receives no credit without an identity-matched, closed interval following verified world/control and a verified effective graphics profile. Generated display FPS, loading screens and unqualified live counters are excluded. The local model is not PortWatch's ranking formula and its percentage is not competitively comparable to the official leader's percentage.

For automatic updates, configure localProgressInputPath and localProgressEvidenceRoots. The launcher reevaluates the real evidence through LocalProgressCalculator every five seconds on a background thread, without spawning an updater process. It does not infer observations from telemetry or award its own test proof. Changes to qualified inputs/proof components appear without restarting the launcher.

localProgressSubjectPath names the immutable subject sidecar bound to the controller run, native process lifetime, runtime SHA, commit, profile SHA and hardware. Active legacy controllers can be matched through their exact run receipt; recorded subjects need positive original closure/preservation or the separately hash-bound reconciliation proof. A matching commit alone never substitutes for an executable identity.

Without input evaluation configured, embedded status.localProgress is used, followed by optional localProgressPath as a calculated-snapshot fallback. An input-evaluation failure clears admitted credit instead of resurrecting an older snapshot. Numeric0 means no verified credit loaded; it is not a measured0FPS or a community rating.

The card shows readiness/game/native credit, evidence coverage and an “evidence checked” time. Hovering shows actual observation times, qualified-window end, missing evidence and the full subject. Calculation time is not a new gameplay observation.

The included Update-LocalProgress.ps1 is an optional hash-pinned offline artifact writer. It never writes shared controller status, launches a game or submits a score. Automatic in-app updates do not depend on running that script manually.

The PortWatch adapter checks public data about every 60 seconds using conditional requests and cached/backoff states. PortWatch's publication workflow is hourly; polling more frequently does not manufacture a new score. A successful check, the last successful fetch and the score's publication timestamp are distinct.

The [published workflow](https://github.com/4lwayz/portwatch-vi/blob/c57a2a2b927d2392d875572e62a49851ca826058/.github/workflows/lab.yml) runs hourly. Its [aggregation code](https://github.com/4lwayz/portwatch-vi/blob/c57a2a2b927d2392d875572e62a49851ca826058/scripts/lab-aggregate.mjs) avoids timestamp-only publication changes. An older publication timestamp alone is not proof of an outage.

Official source endpoints:

- [Published community data](https://portwatch-vi.xyz/data/community.json)
- [Official PortWatch](https://portwatch-vi.xyz/)
- [Official Lab](https://portwatch-vi.xyz/lab/)
- [Toolkit registry](https://portwatch-vi.xyz/data/tracker.json)
- [Toolkit page](https://portwatch-vi.xyz/#toolkit)

The adapter follows the reviewed publication's RT-mode eligibility rules. A published-but-ineligible result is not presented as the ranked leader. Official score/rank data applies to the tested build population, not automatically to the current local commit.

## Nomination outbox

Build Candidate can queue a repository nomination after the actual build, source and preservation gates pass. Nomination eligibility requires the exact public fork/commit/source identity and the current payload's qualification receipt.

Automatic submission follows the user's enabled setting, but acceptance is observed only through the normal official Lab flow:

1. The controller qualifies the exact outbox payload hash.
2. The adapter validates the draft and performs a fresh public repository check.
3. The UI confirms the same fresh qualified path/hash after that asynchronous check.
4. The optional WebView2 window uses the actual official origin and normal OAuth.
5. The service's membership, level/trust and other current eligibility gates are honored.
6. A durable attempt is written before the one permitted nomination request.
7. A result or uncertain outcome remains recorded; an attempted item is never automatically replayed.

There is no embedded secret, cookie export, spoofed Origin, generic HTTP proxy or authentication bypass. Queued, signed out, level gated, submitted, rejected and uncertain are different states.

A nomination is not a Lab FPS report and does not award the fork an official score. If the embedded connection is unavailable, the launcher opens the official browser and preserves the queue.

### Optional WebView2

The launcher compiles without WebView2 SDK references. To enable the embedded official-Lab connection, supply an existing compatible Microsoft WebView2 Runtime plus a reviewed local SDK directory containing:

- Microsoft.Web.WebView2.Core.dll
- Microsoft.Web.WebView2.WinForms.dll
- WebView2Loader.dll for the x64 launcher

Configure their exact SHA-256 hashes and a private user-data directory. The bridge verifies pins before loading. The build script performs no SDK download or runtime installation. Use Microsoft's official distribution and verify the source, signature and hashes before configuration.

## Toolkit actions

The toolkit tab lists the current official tracker entries and opens their HTTPS GitHub source/documentation links. A listing is not automatic permission to install or execute every tool.

Run inventory uses the reviewed fixed inventory implementation for metadata/preflight. Shader census inspects supported cache metadata read-only. Runtime pipeline cache size is not the game's program-record count, and an unknown denominator is kept unknown. The controller writes actual artifacts and history for these actions.

## Lab mode stays disabled

The example keeps labEnabled=false. The dedicated profile requests 1440p rendering into 4K output with frame generation off, but requested settings alone cannot qualify a PortWatch Lab run.

Enable Lab mode only after the complete current protocol, actual effective dimensions, prescribed run, evidence capture and report requirements have been implemented and verified. The UI's operator checkbox is not a certificate. No 540p gameplay measurement is silently promoted to a Lab score.

## Ownership, errors and recovery

The UI and controller exchange unique requests and identity-bound receipts. An active controller heartbeat is separate from command completion. Stale metrics disappear after five seconds; known idle ownership is reconciled read-only every four seconds.

Closing either telemetry window or the launcher does not stop a managed game. Use Stop for the controller-owned session. Cancel applies to a supported owned task. The controller verifies process creation identity and its shared mutex, drains its owned job, and records preservation before accepting completion or promoting a candidate.

An uncertified closure stays blocked for review. Reconcile-WorkbenchClosure.ps1 only addresses the reviewed deferred-profile-close failure after the exact owned process is gone. It retains the original failed result and writes a separate run/candidate/lifetime/profile/source-bound proof; it never repairs performance data or invents a native exit code. Reopening the launcher or waiting for a timer does not erase it. Build/check receipts, logs, private configuration, browser data, game data and run artifacts belong outside the repository.
