# Workbench performance plan

## Goal and measurement

The goal is a sustained 120 FPS experience on the existing RTX 4050 Laptop GPU,
Ryzen 5 7535HS and 16 GB RAM, with frame generation available. Keep runtime/native
FPS, Streamline-reported shown frames and independently measured display/scanout
rate separate. Selecting a multiplier does not establish its actual output.

A qualified gameplay result needs the same executable, effective settings,
hardware, scene and measurement interval; fresh visible 3D output; verified
character or camera control; at least 60 seconds of sustained play; healthy
upscaling/frame-generation telemetry; and positive process-drain and profile
preservation evidence. Loading screens, menus and stale output do not qualify.
A rounded 120 FPS caption cannot certify exact native 120.

## Verified position on 2026-11-30

The base is Foxhound v0.8.2, upstream commit
`7281175102a5c5347380e3fb550962dfe6b73986`.

The original isolated run rendered the opening prison scene at approximately
11–13 reported native FPS in inspected intervals. Later DLSS evaluations failed
with out-of-VRAM error 39 and frame-generation shown counts fell to zero. That
run was preserved as failed performance evidence. A separate closure
reconciliation preserved its original result, and the controller's root-exit
ordering was corrected and tested.

A subsequent isolated trial changed only `VICTORY_TEXTURE_ROOM_PERCENT` to 80,
with the same official executable and Series S / 1080p output / DLSS Performance
960×540 rendering / FG 2× request. It rendered the courtyard and prison-room
sequence and closed with native exit 0, an empty owned job, and unchanged normal
runtime, source and profile.

That trial recorded 7,106 successful DLSS evaluations with no matched evaluation
failure, out-of-VRAM, device-loss or present-error message. Across 549 positive
FG reports, 7,105 enabled presents produced 14,068 vendor-reported shown frames:
a 1.9800 ratio. Eleven reports were below exactly 2×. The log still contained
one unsupported shader-translation warning, an initial optimal-size warning,
an alignment warning and 661 slow-frame timer resets. This is improved observed
health, not a claim of full rendering correctness or a causal FPS improvement.

Memory pressure remains substantial. Available system RAM reached 0 MiB during
the transition; system hard-fault input peaked near 33,230 pages/s, and the game
process's private commit reached 19.04 GB. System paging counters cannot assign
all disk activity to the game. Positive-FG reports still had median submission
preparation of 74.6 ms, with 14.7 ms asking the write watch and 24.6 ms refreshing.
Those phase statistics are descriptive, not additive independent speedups.

Character/camera control remains unverified. Absolute desktop pointer movement
is not the runtime's relative mouse input, and a short key pulse can miss its
8 ms poll. A captured transition can be retained by the input-history API; slow
rendering alone does not prove input loss. Use a bounded visible keyboard check
and preserve an unknown result if there is no clear response.

Native 120 FPS and independently measured display 120 FPS have not been achieved.

## Closed bitmap-word pilot

The isolated bitmap-word candidate changes only `crates/victory-gpu/src/watch.rs`.
It inserts and checks bitmap spans by machine word while preserving the guard,
write-watch, publication, epoch and synchronization behavior. Eleven actual
focused tests passed, including native watch/guard cases in separate processes.
The candidate also completed an isolated ROOM80 rendering trial and closed with
native exit 0, a drained owned job and unchanged normal files/profile/source.
It recorded 7,442 successful DLSS evaluations and no matched evaluation failure,
out-of-VRAM, device-loss or present-error message. Across 616 consecutive positive
FG reports, 7,441 enabled presents produced 14,882 vendor-reported shown frames,
exactly 2.000 by those counters. Independent display FPS remains unavailable.

The matched prison-window pilot did not establish a speedup:

| Per-report scene statistic | Official ROOM80 baseline | Bitmap-word candidate |
|---|---:|---:|
| Submission preparation median | 76.7 ms | 86.45 ms |
| Combined ask/guard phase median | 15.8 ms | 16.75 ms |
| Refresh median | 26.3 ms | 28.6 ms |
| Sparse draw range per frame | 3,950–4,320 | 4,226–4,614 |
| Available system RAM median | 334 MiB | 540.5 MiB |
| System page-input median | 2,412 pages/s | 6,273 pages/s |

The visible scene matched, but animation, draw workload and paging differed.
The bitmap interval contained 513 logged native present intervals and 1,026
vendor-reported shown frames. Its exact native elapsed time was not logged, so
dividing those counts by the report-anchor span would not produce an exact FPS.
Both intervals are rendered-scene engineering evidence, not validated gameplay.
The change remains on the public `perf/bitmap-words-082` review branch; its
correctness tests and successful build do not establish an FPS gain.

The closed bitmap run is `2e586568754a4231a18ab8fc21d5781f`; its original result
SHA-256 is `16C6DA951B3AC8BD544B1817B4A240B99F5EDEA338B4794A10E4CE97FD883E61`.
The scene receipt SHA-256 is
`19D408CEDF97AF52AEC99D91AFD8EF212CECE9377876F6B51B6E01A4E078B1DE`.

## Closed ASK_SPLIT and memory diagnostic

The default-off call-site split and live memory gauges have now been measured
in closed run `9a36a4d0d232496380d4bfde9d9c43b8`. It exited with code 0 at
22:07:43 UTC, with the owned job drained and normal runtime, profile and source
preserved. The diagnostic window was **22:06:20–22:07:30 UTC**: 64 complete
paired reports, 720 native meter intervals and 68.974819 seconds between report
anchors. Exact native elapsed time was not logged; exact FPS remains unknown.

| Component | Frame-weighted wall time per native meter interval |
|---|---:|
| Submission preparation | 49.395 ms |
| Asking, total | 13.814 ms |
| Refreshes | 14.997 ms |
| Early-worker wait, inside asking | 10.083 ms |
| Synchronous asking, inside asking | 0.217 ms |
| Guard-range collection, inside asking | 0.233 ms |
| Guard execution, inside asking | 1.164 ms |

The remaining early-worker wait accounts for **72.99% of asking**. It does not
separate worker scheduling delay from the worker's unfinished `ask_once` work.
The child times are already inside asking; do not add them to preparation.
Totals are reconstructed from rounded rows weighted by their native meter
counts. Independent counter resets prevent strict per-row conservation.

The window recorded 720 FG-enabled presents, none disabled, and 1,440
vendor-reported shown frames: **2.000 by those counters**, with status zero
throughout. DLSS successes increased by 720 with no positive failure rows or
matched OOM, device-loss or present-error events in the window. Sixty SDK
slow-frame timer resets remained. These are not independent display measurements.

This was a changing transition/cutscene with incomplete or black geometry,
not the prior prison-window workload. Sparse reports contained only 420–568
draws and 159–286 dropped without a host pipeline, compared with roughly 4,000
draws in the earlier scene. No character/camera control was established. The
lower preparation time therefore establishes neither a speedup nor gameplay
or 120-FPS credit.

Thirteen asynchronous memory-gauge observations showed 2.582–2.737 GB of
logical mirror spans, 40.675–56.936 MiB of live staging footprints and
52.000–55.500 MiB of scratch, with spare scratch already included. The window's
private-commit peak was 17.570 GB; that sample had 256 MiB available system RAM
and 9,916 system pages input per second. Across the mixed loading/transition/
closure lifetime, private commit peaked at 17.582 GB and logical mirror spans
at 2.779 GB. These different domains cannot be added or subtracted to identify
the missing allocation category; logical spans are not committed or resident
bytes, and system paging is not game-only I/O.

The source and closed evidence are pinned below. Only hashes are public here;
raw logs, images and machine-specific paths remain private.

| Evidence | Commit or SHA-256 |
|---|---|
| Measurement source commit | `1dcd582c656a238d20e587e408a25465367c2d0b` |
| Instrumented `host.rs` | `7AD83DC8FE53CE687891426FFB3B322342C3F98A01C7F6315D5E83D39B5171C7` |
| Instrumented `shadow.rs` | `09B5201503C37B521DF8522CAE180D6675581AE0DC9C96CE7125AE18078FAF3D` |
| Runtime executable | `1A4C7107CCD836C04B8B29341B8542EF54577C438BAD5BE0BDDE28C40F514440` |
| Original closed result | `782BF60B85BA87AE16E324678906119BF369CA55BED5ABDCF871E0088912445D` |
| ASK interval analysis | `1B2574D0F6884BE9C5A1BFEE4F95E291235C1706B0BF075E0EA062D6D46A46E5` |
| Memory interval analysis | `46EB285893A7667905B325F5B226F19F8999E278D3F2633E2520D527D82EF810` |
| Memory lifetime analysis | `DEC2F5807F08DE0A9A19C004F235FD4B929C8330F2590FBE57224B35C672EFF4` |

## Next controlled comparison

The next prepared comparison changes exactly one environment value:
`VICTORY_ASK_FIRST=0`, retaining the same executable, ROOM80 and other settings.
It is **unmeasured** and has no guaranteed gain: moving asking back onto the
submitting thread may remove overlap as well as worker overhead. Its environment
SHA-256 is `66ED7FD08A1672876E9F63FE06374BCD573DD875DBA30887DABBB317834EBD75`;
the prepared configuration SHA-256 is
`0388998DB8D9E3B8BC6483C6181B370FA743D0054E77BE81DF19264EA9115DBA`.

A warm request was prepared but **not launched**. Another game was observed
using the Windows GPU, so GPU tasks are held. No new trial or warm completion
is claimed, and there is no automatic restart when RAM crosses a threshold.
The official baseline, with 28 local progress points, is restored as the default
selection while this work is held.

Build with the pinned toolchain and upstream `dist`, fat-LTO, single codegen unit
and `x86-64-v3` settings. Reuse private compiler dependencies, keep completed
candidate executables immutable, and never replace the normal runtime. Run the
game and compiler sequentially on this laptop.

Future comparisons retain the 80% texture-room setting while changing one
measured policy at a time. Match the visible scene and requested/effective
profile, record actual shader-cache identity, and compare CPU phase costs,
supported frame counts, draw workload, DLSS/FG health and paging. The baseline
trial's monitor layout changed during execution, another cross-run limitation.

## Memory attribution and held allocation experiment

The next memory investigation is authoritative title-side commit/decommit
accounting, counting unique backing separately from alias views. The new gauges
do not identify the dominant private-commit category or justify an allocation
policy change. Spare and fragmented pool capacity also remain unmeasured.

The bitmap run reached 0 MiB available physical RAM and a 19.462 GB peak
game-process private commit. The proposed, default-off experiment gates
only new speculative staging growth when the existing cached physical/commit
headroom falls below 1 GiB. Existing committed staging slices and mandatory
table-bound or synchronous bake uploads must remain usable. Both pooled growth
and the unpooled fallback must obey the gate, with deferred slots left pending
before descriptor publication.

This is a soft growth condition, not a guaranteed physical reservation or a
measured saving. Unknown cached headroom retains the old behavior. The gate
must pass its policy and required-upload checks before an isolated runtime
trial. Measure image completeness and texture backlog alongside memory and
frame preparation; fewer allocations alone is not success.

The memory gate remains **HOLD**, with no Windows deployment or runtime trial.
Review found a concrete retry prerequisite: an optional upload can set a
command list's first-use marker before staging is available. If it then defers,
the same list's later required use must actually retry instead of treating that
marker as proof of a completed upload. Do not enable the new gate until this
optional-denial-to-required-use case is resolved and covered by a meaningful
fixture. The initial four policy tests alone do not establish that behavior.

## Faster build iteration

The controller now keeps compiler dependencies in a private reusable cache,
uses the upstream optimized `dist` profile, and copies each accepted executable
into an immutable per-run snapshot. A current Cargo artifact and successful
build-finished record are required even when Cargo reports the executable fresh.
Full compiler/flag identities are validated despite the shorter Windows-safe
cache-directory name. Failed or cancelled builds retain the previous selection.

Six Windows fixture groups passed. The first full compile took 6 min 38 s but
was correctly rejected for promotion because an owned descendant remained
after Cargo exited; cleanup and normal-file preservation were verified. Two
subsequent clean invocations reused the cache, reporting 0.22 s and 0.23 s in
Cargo and approximately 5.69 s and 6.74 s for the complete controller workflows.
They emitted current fresh-artifact records, closed with exit 0 and no remaining
owned process, and produced separate immutable snapshots. The earlier
executable and manifest hashes remained unchanged after the second build.

These are no-change rebuild measurements. Source changes can require new
compilation and linking; the numbers are not a promise for every future edit.
The final verification run is `2bdc6fffeeb7470898204a6f8bd67a70`, result SHA-256
`07951F78C2AFFA3E9EF6EDD8E414FD713DF09A8EDED8890437F442C22C13E3E7`.

After this comparison, address the remaining measured guard/refresh and memory
costs. A smaller admission budget can move pressure into system memory; do not
treat it as a free fix or a guaranteed physical reservation. Do not drop required
draws, weaken memory coherence, terminate unrelated programs or add automatic
RAM-threshold restarts to produce a better counter.

## Numeric local progress

The project model is `score = 10 R + 30 C + 60 F`.

- R: five evidenced tooling groups—UI, telemetry, owned lifecycle, warm-up, and
  public data/toolkit readiness.
- C: contiguous observed milestones—launch, visible output, 3D world, verified
  control, and at least 60 seconds of validated gameplay.
- F: qualified native gameplay FPS divided by 120, capped at 1. Unknown native
  performance contributes no verified credit and remains displayed as unknown.

The completed official texture-room trial has 28% verified local credit: 10 readiness
points and 18 observed-game milestone points. Control and native gameplay
performance remain unqualified. Evidence is bound to executable, commit,
profile, hardware and process lifetime; the running launcher recalculates when
that evidence is updated.

The experimental bitmap and closed diagnostic candidates each have 26% verified
local credit: 8 readiness points and 18 observed-game points, with no native-FPS
credit. Shader-cache hits did not certify complete warm-cache identity, so those
two readiness points were not copied across. The diagnostic score is bound to
its own executable and evidence; the restored official default retains 28%.

This local percentage is not PortWatch's community formula and is not
competitively comparable to its published leader. An upstream rating does not
become the local fork's rating. Do not substitute another CPU to manufacture a
supported hardware entry or submit a 540p/FG-on trial as the official Lab profile.

## Launcher, toolkit and submission

The published fork is `cxshoutt-print/ezportz`. The launcher provides built-in
and pinned telemetry panels, separate native/vendor readings, real nullable
sensors, logs, public PortWatch comparisons and its toolkit registry. Read-only
inventory and cache-census workflows have been exercised. Runtime cache counts
are not shader coverage percentages without the correct denominator.

PortWatch is checked at most once per minute; its score-publication workflow is
hourly. Publication time, successful fetch time and check time stay distinct.
Faster polling cannot create a newer official score.

A source-bound fork nomination is queued. The official embedded Lab initialized
successfully and reached Fluxer sign-in, but no eligible signed-in session was
available and no nomination POST was attempted. Refresh source qualification
before an eventual authenticated submission. A nomination is not a Lab report
and does not award an official score.

Only project source and appropriate synthetic fixtures belong in the public
repository. Private configuration, game data, images, caches, logs, credentials
and account state stay outside it.
