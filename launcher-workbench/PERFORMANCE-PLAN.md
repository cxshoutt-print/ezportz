# Workbench performance plan

## Goal and measurement

The user goal is a sustained 120 FPS experience with frame generation available.
Keep three readings separate: runtime/native frame rate, Streamline-reported frames
shown, and independently measured display/scanout rate. A selected 2x multiplier
does not establish a doubled output rate. The current machine has an RTX 4050
Laptop GPU, Ryzen 5 7535HS, and 16 GB RAM.

A successful performance result needs the same executable, settings, hardware,
scene and measurement interval; visible fresh 3D output; verified control; at least
60 seconds of sustained play; healthy upscaling/frame-generation telemetry; and
positive process-drain and profile-preservation evidence. Loading screens,
unchanging output after an upscaler failure, and menus do not qualify. A rounded
120 FPS caption is insufficient to certify exact native 120.

## Current verified position

- Base runtime: Foxhound v0.8.2, upstream commit
  7281175102a5c5347380e3fb550962dfe6b73986.
- The official runtime loaded and rendered the opening prison scene.
- DLSS initially evaluated successfully and Streamline reported frames shown.
- The inspected 3D interval reported approximately 11–13 native FPS. This was
  not a controlled gameplay benchmark.
- Later DLSS calls reported out-of-VRAM error 39 and retained old output.
  Requested frame-generation presents continued while reported shown frames fell
  to zero. That interval earns no performance credit.
- Late CPU preparation samples were about 94–99 ms/frame, with substantial
  write-watch and refresh work. The GPU was also idle behind CPU submission.
- The owned test was stopped. A root-exit ordering race initially deferred
  isolated-profile closure. A separate reconciliation rechecked the stopped
  lifetime, source, protected runtime and normal profile; the original failed
  result was preserved. The controller now waits for both an empty job and the
  retained root-process handle before inspecting exit or closing the profile.
- Native 120 and independently measured display 120 have not been achieved.

## Next experiment: restore DLSS and frame-generation health

Trace the renderer's actual texture admission budget, Windows video-memory
budget, temporary allocations and Streamline needs. Reserve headroom before
large transient DLSS/FG allocations rather than reporting success from a stale
output image. Use one isolated candidate/configuration at a time.

A smaller GPU budget can push resources into system memory. Because this
machine's RAM was already pressured, do not treat a lower VRAM limit as a free
fix. Compare allocation failures, paging, fresh output and CPU/GPU timing along
with FPS. Do not add dropped draws or disable required rendering as an
optimization.

## Then reduce the measured CPU bottleneck

1. Re-establish a stable same-scene baseline after the memory failure is resolved.
2. Revisit the previously tested bitmap-word algorithm against the new upstream
   guard/refresh implementation. Its old measurements were workload-dependent;
   it is a candidate, not a demonstrated win in this base.
3. Attribute remaining guard, publish, write-watch and refresh costs before
   changing their synchronization. New upstream already includes bulk guards,
   scratch reuse and several earlier allocation reductions.
4. Verify memory/graphics coherence for each change, then run an isolated
   comparable measurement. Keep a change only when the result supports it.
5. Retest frame generation with actual reported shown frames. Independent
   display-rate capture remains unavailable in the current ETW permission context.

## Numeric local progress

The launcher's local score is a project progress measure, separate from
PortWatch's community rating:

`score = 10 * readiness + 30 * gameMilestones + 60 * nativeProgress`

- Readiness: five equally weighted, evidenced groups—UI, telemetry, ownership,
  shader warm-up, and data/toolkit checks.
- Game milestones: launch, visible output, 3D world, verified control, and at
  least 60 seconds of sustained play. Only a contiguous evidenced sequence earns
  credit.
- Native progress: a qualified native gameplay interval divided by 120,
  capped at 1. Unknown measurements remain unknown and contribute no verified
  credit. Approximate captions never certify native 120.
- Evidence is bound to executable, commit, profile and hardware. The latest
  qualified comparable interval is used, rather than the best historical number.
- New evidence updates the numeric score without restarting the launcher.
  A failed or changed component can reduce verified readiness.

This score is not comparable numerically to a published PortWatch rating.
PortWatch's official rating remains a separate field and follows its own
protocol, hardware normalization and publication rules. Do not substitute a
different CPU model to manufacture a supported hardware entry.

## Publication and submission

Publish only source and synthetic fixtures. Private configuration, game data,
screenshots, cache contents, logs and account state stay outside the repository.
The launcher queues a source-bound nomination for the verified fork and submits
only through PortWatch's official authenticated flow when eligible. A queued
draft is not a successful submission, and a single local run is not a published
community score.
