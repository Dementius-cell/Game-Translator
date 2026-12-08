# Menu r15 source status

Updated: 2026-12-07 (Europe/Moscow). Delivery: [issue #59](https://github.com/Dementius-cell/Game-Translator/issues/59); release gates: [#30](https://github.com/Dementius-cell/Game-Translator/issues/30). **Overlay stability is unresolved.** This is a development status, not release acceptance.

## December 7 distribution planning baseline

Published source is at `aea3c15`. The owner checked a separate local test build. The rejected 750 ms hold is removed from source. Issue #59 remains open. A separate pre-navigation disappearance lasted 1.44 seconds after a proposed association. Its exact detector input is unavailable, so the cause remains unverified.

Preparation for a smaller GitHub distribution starts from the same source baseline. The measured local test build occupies 5,042 MiB unpacked. The detector directory accounts for 4,849 MiB and the seven bundled Tesseract data files for 16 MiB.

The agreed GitHub distribution is a portable Windows x64 ZIP. On first run, the app checks the environment and opens an interactive component menu. Users confirm which OCR components and languages to download after seeing download size and required free space. The app resolves portable paths relative to its executable and can use a separate user-selected component folder. A missing component folder or language is reported in the menu. Local package import is out of scope. First-time component installation and translation require network access. The app can open its interface and settings without a connection. Delivery checks target Russia, the EU and North America. Primary and reserve sources must deliver the same pinned bytes.

Windows OCR is an explicitly selected emergency mode. Its acceptance requires a portable smoke test on Windows without NVIDIA. If the system requires package registration, the portable app reports that the mode is unavailable on that system. GitHub issue #30 still records the previous offline installation requirement and needs to be aligned with the agreed distribution before release acceptance.

The local portable implementation uses a self-contained Windows x64 app and downloads OCR artifacts on demand. The package builder is `tools/build-portable-components-release.ps1`. Its ZIP and checksum are generated build outputs. The embedded catalog pins Python, all GPU wheels, the detector model and the available Tesseract models. GPU installation stages the runtime and checks detector startup before activation. Live game acceptance, the Windows OCR check on a clean Windows host without NVIDIA, and availability from the three target regions remain open.

## Current source and installed behavior

The December 4 local development package includes the single-copy zone and candidate crops and the two earlier Application fixes for [issue #60](https://github.com/Dementius-cell/Game-Translator/issues/60), on 9167502. The installed detector host supports shared memory. The packaged November 28 worker selects BMP. An accepted OCR observation now clears a recognition failure while preserving the translation retry policy. A visible capture-excluded overlay drops a lost zone before capture of the next zone. The December 4 Release build completed with zero warnings or errors and 1744/1744 local tests passed. All nine development-manifest file hashes were verified after installation. The November 28 protected-mode run exercised normal operation. Both #60 failure paths retain synthetic coverage only. Persistent cache hits update the entry and the global counter in one transaction after a preliminary lookup. Opted-in keyboard diagnostics can use a manually selected window or the foreground game window at hotkey start. The owner verified automatic binding and key events in a stopped-session report.

On December 5 the owner requested removal of the rejected ADR-046 experiment. Builds from the December 5 source revoke the published menu translation on the first fresh contradictory OCR result. A replacement still requires detector-validated observations under the selected confirmation policy. The UI run option, marker lookup and hold-specific diagnostic fields were removed. The December 5 Release build completed with zero warnings and errors and passed all 1,726 tests. The installed December 4 build still uses its existing local rollback marker.

## December 4 protected-mode run

The stopped report covers 65.37 seconds with recording off, 347 successful captures and 395 published snapshots. The lifecycle and presentation histories dropped no events. Capture and OCR reported no failures and no published item expired due to source age. Source frames show a change of settings section after the Down key at 40.71 seconds. A separate edit of one value in place could not be established.

| Before the first navigation | November 28 | December 4 |
| --- | ---: | ---: |
| Observation window | 38.16 s | 40.71 s |
| Median capture completion | 44.8 ms | 38.0 ms |
| Median wait recorded at OCR start | 426.4 ms | 414.2 ms |
| Published entries removed in the next snapshot | 42 | 37 |
| Returns under the same ID before navigation | 36 | 32 |
| Median gap for those returns | 1.81 s | 2.69 s |

The runs had different capture sequences and loads. The faster capture measurements do not establish an improvement in stationary-label visibility. The 37 removals on December 4 comprised 18 speculative contradictions, 13 accepted text-version changes and six proposed associations. On the genuine section change, the 11 old central-panel label versions cleared between 0.272 and 0.682 seconds after input. Their published translations also disappeared from that panel and stayed absent through the rest of the run. The matching WPF callback occurred at 0.694 seconds, before composition.

For all 32 same-ID returns, the published generation and text version matched three OCR starts on distinct sources. The median time from the first missing snapshot to the first start in that final triple was 1.526 seconds. In 20 gaps OCR had already started at least once for the same ID after disappearance and before that triple. The median span between the first and third starts was 1.064 seconds under the 500 ms minimum start spacing. From the third agreeing observation to publication the median was 0.6 ms, and from publication to the next snapshot it was 8.8 ms. The queue wait reported at OCR start can overlap the required spacing. Before the successful triple, 66 scheduler samples covered 23 of those gaps. They recorded minimum spacing 41 times, no pending frame 12 times, full OCR capacity five times, OCR already active three times, a visual-quiet wait three times and unconfirmed grouping twice. No sample showed an eligible item with spare capacity. Sampling cannot rule out a wait between observations.

**Action caption beside a boxed key.** Its track disappeared seven times before navigation. Six gaps ended before the section changed and lasted 1.686 to 6.735 seconds. No other published candidate covered the center of the caption in any of the seven gaps. In the longest, OCR repeatedly changed its reading of the key and tracking changed generation. Publication followed the third agreeing observation by about a millisecond. That reading still misidentified the key.

Native OCR reproduced all 67 logged readings of this track from distinct source observations. For 52, the full frame was also available and the crop matched it byte for byte. Of 63 joint key-and-caption crops, the caption read correctly in all 63 and the full line in none. The other four crops contained only the caption. Reading the known key-face interior and caption separately recovered both in 63/63 joint inputs. This used manually located rectangles. Replaying the packaged detector on 112 matched full scans reproduced the logged candidate counts. It put the key and caption in one box on 107 scans and in separate boxes on five. In an offline probe using those five unpadded box pairs, OCR read the caption correctly four times and the key zero times. Three pairs occurred among the 19 matched detector completions during the longest gap.

With automatic face location, separate OCR of face and caption corrected 59 of the 63 joint game inputs. On 648 independent renderings it fixed 307 complete lines and broke 26 previously correct lines. A second trial kept the original caption words and changed the prefix only if OCR of the face interior and the whole prefix agreed on a single character. It also fixed 59 game readings. Across 1,368 independent renders it fixed 12 and lost no previously correct line. However, on 632 controlled edits using the captured backgrounds it lost the distinction between three pairs of different letters and one pair differing by a printed dot. Baseline OCR gave different readings in those pairs, sometimes already wrong. Neither trial qualifies for installation. All inputs, working probes and detailed traces are ignored local evidence.

**Coverage of the numeric field.** In the November 28 gap of 17.833 seconds for one ID, another published candidate overlapped its field for 2.777 seconds. For the other 15.056 seconds no published candidate overlapped it. On December 4 the comparable 12.950-second gap had zero overlapping published candidates in all 74 snapshots. OCR started 17 times in that field across four generations. The first start came after 0.455 seconds. The third agreeing observation finally arrived at 12.939 seconds and publication at 12.940 seconds. These coverage checks use the source bounds of published candidates.

Native OCR reproduced all 18 accepted readings during this episode, including the triggering reading whose OCR started before the first missing snapshot. Thirteen inputs also matched their full-source crops byte for byte. The last three came from different source captures and had identical OCR input pixels. Comparing the reading with the printed amount showed two extra digits and incorrect separators. The translation input preserved the OCR text, and the published cache hit preserved the extra digits.

Detector replay matched logged raw counts on all 38 available full scans from the gap and its half-second margins. One box covered the unit and amount on 35 scans. On three the amount alone was covered. A matched full scan was available for one of the four track retirements. Its box started 34 pixels farther right than the preceding full-width box and excluded the unit. The raw detector input for the other three retirements is unavailable.

### Dispatch during capture and detection waits

The earlier two-second rediscovery, FIFO position, association cadence and between-capture wake-up experiments are recorded below. This check concerned an already queued input becoming ready while the next capture or detection was in progress.

All 5,603 OCR starts matched the immediately following work-start event and a unique capture-completion record for its leased frame. For the first start in each of the 32 successful triples, dispatch on the same captured input could have advanced by at most 114.5 ms at the median and 269.7 ms at the maximum, even with unlimited slots and no minimum spacing. These bounds start at the later of capture completion and the first missing snapshot. They do not predict the effect of processing a different earlier frame.

One stationary field was absent in 11 snapshots over 2.133 seconds. Its first successful input had arrived 191 ms before dispatch. Grouping and periodic recognition were already established, the previous lease had completed, and 531 ms elapsed between starts. The last interval fell inside a pending capture with no new OCR input offers. The active count was one before dispatch and two immediately after it, with no intervening starts. Two slots were available for about 30 ms after the mandatory interval elapsed. Native replay reproduced all six readings checked around this gap. Five crops also matched their full sources. The final three crops were byte-identical across distinct captures.

An isolated Application build shortened the existing timer **inside a capture or detector wait** only when a free slot could serve a pending periodic track at its next allowed start. Selection still used the regular queue. Both arms used the packaged detector and OCR, a local test translator, 125 ms polling and a controlled 35 ms asynchronous capture delay. The order was baseline, trial, trial, baseline.

| Published overlay outcome | Installed Application | Shorter timer |
| --- | ---: | ---: |
| Synthetic crowded menu, restore after reappearance (8 cycles per arm, median) | 3,224 ms | 3,166 ms |
| Clear the old translation on direct replacement | 480 ms | 373 ms |
| Clear the old translation after erasure | 121 ms | 146 ms |
| Stationary game frames, removals / returns in each measured sequence | 5 / 4 in both | 5 / 4 in both |
| Median completed gap on those stationary frames, per batch | 1,230 ms, 1,408 ms | 1,245 ms, 1,304 ms |
| Share of observed time without the 11 stationary panel translations, per batch | 13.91%, 15.42% | 13.90%, 14.30% |
| Last of nine common old translations cleared on the recorded section change, per batch | 169 ms, 149 ms | 166 ms, 153 ms |

The stationary replay warmed on five saved frames, then consumed the same 26 saved frames in source order. The transition replay used a separate five preceding frames and ten post-input frames. Each replay issued fresh capture origins on its own clock. The table measures the published overlay throughout these replays. The synthetic erasure result varied by batch. The runtime trial gave no consistent reduction in stationary disappearance or duration across both pairs and stays outside the product. Reopen this scheduling change only with evidence of a larger ready wait that delays a correct translation.

The field with the 30 ms wait was an isolated printed key name. Two uppercase readings produced no translation groups. Three lowercase readings on the final identical crops each produced one group, and the live result translated the key as an ordinary word. Forcing upper and lower case on each of those five inputs while keeping its pixels and text bounds fixed reproduced the change in grouping. Faster dispatch alone cannot correct that output.

Across all 32 pre-navigation returns, the first WPF render callback for the republished generation and text version followed its first snapshot by a median of 30.5 ms and at most 87.2 ms. In one return a later snapshot containing the same version supplied that callback. All 32 absence intervals also reached a callback, after a median of 29.0 ms. These measurements end before composition.

### Isolated key name and ordinary menu word

The packaged detector, OCR and translation projection were exercised on 40 synthetic full menus. Sixteen pairs assigned the same target word to two different roles, a keyboard binding and an ordinary menu item. Eight further scenes printed a different letter or added punctuation. All 40 section headings were read correctly and the detector isolated the target once per scene.

- For the name implicated in the game gap, 12 pairs covered three printed cases, two fonts and plain or light-backed text. OCR produced the uppercase key name in all 24 scenes. The projection excluded all 12 bindings and all 12 ordinary items.
- For a different binding with an ordinary word of the same spelling, four pairs yielded a lowercase word. The projection retained all four bindings and all four ordinary items. Ignoring case when excluding the binding would remove those four ordinary items.
- The eight edited ordinary items retained the correct letter or punctuation and reached translation projection. In seven of the 16 role pairs, the engine-entry pixels, bounds and detector line hints were identical across different roles. All 16 pairs shared the same OCR string and projection outcome within each pair.

These controls establish a limit on decisions made from a single candidate. A role-dependent fix needs independent evidence from the surrounding scene. The two roles can share the same local input even when the nearby section heading is legible. Working images, probes and transcripts are local-only.

### Waiting for geometry after OCR

The scheduler stores one completed reading per candidate while it awaits detector geometry. Matching all 5,603 starts by candidate ID, generation, source ID and source timestamp found 5,594 accepted observations and one explicitly retired result. The eight starts without a terminal OCR event had no later start on the same generation. Five preceded a retirement or a new association and three fell within the last half-second of the report. The trace cannot distinguish cancellation from abandonment for those eight.

During the 32 completed pre-navigation gaps, the returning candidates had 184 OCR starts while absent. Of these, 183 reached an accepted observation before the corresponding return. The remaining start preceded a new association. The interval from task collection to acceptance, estimated from the recorded work age and event times, had a median of 14.7 ms and a maximum of 125.2 ms for the 183 observations. A newer reading overwriting a completed one in the same generation does not explain these gaps.

All 183 accepted observations contained recognized text. Twelve yielded no translation groups, all on the same isolated key. Nine of those occurred in its 12.515-second gap. Six version-change events with the same single translation input as the previous reading all followed new geometry associations. The four complete gaps for that key totalled 22.807 seconds out of 107.633 seconds summed over the 32 returning elements. Intervals for different elements can overlap. No published candidate covered the key center in any of its 132 gap snapshots. The first and last inputs of each successful triple show the same printed key. Treat recovery of that key separately from recovery of correct menu-label translations.

## Retained improvements and evidence

| Method | Evidence and current disposition |
| --- | --- |
| Fresh cached association (ADR-045), fixed anchors and bounded relative geometry | Retained with separate local rollback. Enables independent reconfirmation after padding jitter; first transition still removes the old result. Dynamic bounds are not a fixed screen grid. Overall flicker remains open. |
| Preserve queue position across speculative suppression | Retained; fixes pending work repeatedly moving behind newer requests. Deterministic scheduler coverage; does not eliminate service-capacity limits. |
| Preserve established periodic OCR cadence across association | Retained; new generations keep cadence and last-start time, never old text/source authority. Synthetic moving-background reproduction passed for unchanged and changed text. |
| Up to three exclusive reusable native engines on the narrow English horizontal menu route | Retained. Offline fresh/reused outputs matched all 405 inputs, including blocks/words, sequentially and with three workers. Concurrent median call time 37.8 to 9.1ms. A later fresh-engine replay reproduced all 87 selected failure-associated outputs: reuse-state contamination was not supported for those samples. |
| Live queue/service improvement after native reuse | Two noncontrolled owner runs: OCR median 56.2 to 14.6ms, P95 88.5 to 50.1ms; queue median 888.05 to 412.1ms, P95 1147.3 to 560.7ms; association-to-publication median 3164.923 to 1544.535ms, 15/15 later intervals completed. Published source-expiry events fell 5 to 0 in that pair, but returned in the later multi-menu run. Performance improved; expiry and flicker are not eliminated. |
| Guarded recognition margin and minimum-RGB chromatic preparation | Retained only under existing geometry/pixel/route guards. Scoped margin probes improved without observed regressions; chromatic probe: 488 cases, no correct-to-incorrect regression. Other dim/outlined/textured inputs still fail; do not broaden guards without negative controls. |
| Conservative keycap/rating projection | Retained with raw OCR preserved. Owner logs confirmed isolated decorated-key exclusions. Mixed controller icons, badges and ordinary-label errors remain unresolved. |
| Diagnostic corrections | Retained: proposed/previous/fixed-anchor geometry, exact engine-entry OCR inputs, 250ms capture sampling, removal reasons and bounded presentation history. These improve evidence; they are not stability fixes. |
| Recording/HUD changes | Recording switch works; cyan diagnostic panel removed. Recording intentionally hides overlays during capture and cannot measure normal protected-mode flicker. Baseline tests use recording off. Font-fit work is separate from the disappearance priority. |

## Rejected or inconclusive methods

These are finite offline experiments unless identified as an owner game run. Private images, actual text and harnesses are not public fixtures. Do not repeat a rejected method without new evidence or different controls.

| Method | Result and disposition |
| --- | --- |
| First nonempty contradiction held up to 750ms (ADR-046) | Rejected after the owner run of 0300108. The December 4 package uses the local rollback marker. Removed from source on December 5. |
| Raw-text return within 750ms as predicted success count | 54/88 earlier removals had a raw return in that window. Not a projected-authority replay or 54 prevented disappearances; geometry, capture and occlusion also matter. |
| Universal padding | Regressed 9/144 synthetic controls. Rejected; the distinct guarded missing-margin correction above remains. |
| Extra source margins 15/25/50% on 25 inputs | Baseline 18 correct; variants 16/19/21, with 6/5/3 regressions. More aggregate matches do not justify breaking previously correct text. |
| Directional and stroke-guided margins | Best directional variant 20/25 versus 18 baseline but 2 regressions; stroke-guided 16/25 with 1 fix and 3 regressions. Rejected. |
| Cubic enlargement 2x/3x | 34/53 and 30/53 versus 41/53 baseline. Rejected for these inputs. |
| Segmentation changes | SingleLine 41/53; RawLine 33/53 with 11 regressions. SingleBlock/Sparse reproduced baseline outputs. No justified improvement. |
| Adaptive processing at saved engine entry | 3/53 in this probe, but it does not reproduce the whole-profile adaptive route faithfully. Inconclusive for profile-level Adaptive; do not claim that route was fully tested. |
| Stronger chromatic suppression | 29/53 versus 41/53, 12 regressions and 0 fixes. Rejected; preserve the narrow minimum-RGB gate. |
| Contrast-derived identity mask | Matched 11 adjacent stable pairs and 8 fixed discovery canvases, but falsely ignored 4/12 dim added-dot controls. Rejected: can miss actual punctuation changes. |
| Treat a light boxed prefix as a removable control icon | Geometry also accepted legitimate boxed letters/numbers. Rejected; shape/confidence alone cannot justify deleting meaningful content. |
| Local key-box/glyph polarity transforms | 528 paired cases examined. Some glyphs improved, but previously correct synthetic captions regressed and real prefixes remained unstable; outlined/clipped icons were not covered. Rejected. |
| Assume observed detector jitter is nondeterminism | Repeated exact-source replay of 8 selected triggers returned identical raw detections. Strict/nested guards rejected those geometry changes. No basis for global tolerance relaxation. |
| Remove trailing punctuation by relative symbol geometry | Two removals of the same caption traced to OCR reading a neighboring icon as punctuation. A near-square symbol, at least 1.2 times the preceding text height and separated by at least 0.35 times that height, flagged both errors. With the aspect ratio fixed at 0.8–1.25, it also flagged 34 of 106 correctly recognized synthetic captions with meaningful separate symbols (126 tested). Rejected as a deletion rule. |
| Hold translation based on icon contour similarity | On two pairs from the same caption, the cosine distance between smoothed image gradients was at most 0.00426. A threshold accepting both pairs detected all four middle-segment changes but missed 6 of 12 synthetic added dots. Rejected as a standalone hold rule. |

The two exact-input replays also tested reciprocal exchanges of the caption and icon regions. In the first episode the OCR suffix followed the caption-side pixels. In the second both mixed inputs produced the suffix. Neither region alone consistently explained the switch. Symbol-level replay placed the extra punctuation on the icon in both episodes. These are offline observations from one caption.

## November 28 protected-mode run

The final stopped report covers 73.93 seconds, one zone, 395 successful captures and 358 published snapshots. Lifecycle and presentation histories report zero dropped events. The two navigation key presses occurred 38.16 and 59.57 seconds into the run. Sampled source frames show the first tab, the second tab and the return. The report contains zero OCR failures, capture failures or source-expiry invalidations.

Before the first navigation, 42 removals of published entries reached the next snapshot. The authority reported 17 speculative text contradictions, 11 accepted text-version changes, 11 proposed associations and three candidate disappearances. In 36 cases the same candidate ID returned before navigation, with a median absence of 1.81 seconds. At the two transitions, 33 and seven previously published IDs respectively were absent throughout the settled destination interval (from two seconds after the key press until half a second before the next input or end). The first snapshot clearing all those IDs followed the key press by 0.42 and 0.66 seconds respectively. These are pipeline snapshot times.

Two removals of one ordinary label produced snapshot gaps of 8.41 and 3.48 seconds. All four corresponding full source frames show the same final letter. The narrower engine input in the second episode excludes the bright center of its final stroke. The engine substituted the letter in one episode and omitted it in the other. In the longer gap, OCR kept running roughly twice a second. Three consecutive correct observations finally met the configured confirmation requirement. The translation was published about a millisecond after the third observation.

The local native replay matched all four recorded readings on byte-exact crops from the corresponding full source frames. Exchanging the two observed windows on each frame showed different causes: the first mistake required the combination of the later frame and later window, while the second followed the narrower window on both frames. A larger same-label check covered 22 of 27 starts with changed windows and an identified previous accepted OCR input before the first navigation. The five remaining starts lacked an exact full-frame sample. Replaying each current window reproduced all 22 live readings, 12 correct. Using the previous accepted window on the current frame fixed five errors and introduced two. Choosing the reading with greater final-word confidence fixed one error and introduced two (ties kept the current window). Neither rule qualifies for installation. Inputs, transcripts and harness output remain local-only.

### Ordinary label with an intact or clipped final stroke

Native OCR reproduced 61/61 recorded readings of the same label before navigation, including 47 correct complete lines. Subtracting the periodic color pattern fixed three and broke twelve. It also broke four of twelve previously correct historical real inputs. Of the 61 samples, 46 had a full source frame matching the OCR crop byte for byte. Five crops excluded the center of the final stroke and all five readings were wrong. Restoring just the two missing source columns with the original detector hint recovered the final word in one case and the complete line in none. Equal-width background columns recovered neither. This recrop used a manually located stroke for diagnosis.

In the 8.41-second episode the stroke was intact. The application had selected additional source pixels around the detector line. The resulting inset detector hint bypasses both the native minimum-RGB preparation and the synthetic border. In isolated replays with the original hints, enabling only the existing minimum-RGB preparation on these contexts improved the 61 inputs from 47 to 50 correct, including the triggering error. Enabling only the border gave 47. Replaying 383 matching inset inputs across eight sessions reproduced every recorded baseline. The full-context preparation fixed eight readings, all of the same label, and changed no other transcript. The latest session overlaps both sets.

A synthetic menu test varied digits, punctuation and narrow letters in a fixed field. The actual application selected the expected context pixels on 96 inputs. Whole-context minimum-RGB fixed six full lines and broke one previously correct decimal value. Restricting the transform to the added margin broke two correct controls and still misread both triggering inputs. On the 383 recorded inputs, the margin-only variant fixed one and broke two. Keep both variants offline. No runtime change or new owner recording follows from this experiment.

### Numeric field removed and rediscovered

A separate disappearance before navigation had an exact detector source. Five full-scan replays used the recorded preset and matched source identity, source timestamp, pixel hash and logged raw candidate count. In the two preceding matched scans, one box covered the leading unit and amount. In the triggering scan the sole overlapping raw box started 34 pixels farther right and excluded the unit. The next two matched scans again covered the whole field. The source samples around the trigger show the same unit and amount. The split in track identity began at detection, before OCR or translation.

The narrow track was retired after 0.315 seconds. A successor covering the full field reached the published snapshot 3.859 seconds after the first snapshot without it. Five byte-exact OCR inputs from distinct source timestamps reproduce the five logged readings. All show the same amount. The first two readings preserved its digits but disagreed on separators. The last three had byte-identical engine-entry pixels at distinct source timestamps. All three agreed on a reading with two extra digits, and the pipeline published that text version. Native symbol replay reproduced all five transcripts. The five images have the same eleven horizontal spans of bright ink. In the first two readings each span has one symbol. In each of the last three readings, the two extra symbol boxes overlap the right-hand portions of two printed digits. The separator boxes stay on their own spans. Agreement across fresh inputs can confirm a repeatable OCR error. This is a pipeline observation, with monitor presentation unmeasured.

### November 29 numeric recognition and detector replay

The five successor observations contain three distinct OCR bitmaps. Splitting the unit from the amount gave correct digits in one of five observations. Reading each occupied span as a separate character gave zero. On 256 independently rendered amounts, the two methods broke 31 and 104 previously correct complete lines respectively.

One offline correction compared repeated glyphs inside the current line. When two overlapping OCR digit boxes occupied the same bright-ink span, it required at least two other single-symbol spans with the same binary pixels to agree on one of those digits. This gave the correct digits in all five observations. All five complete readings still had separator errors. A second correction interpreted a single connected mark descending to the left below both neighboring digits as a comma when OCR read a period. Together the rules recovered all five complete readings. A selective search of nine saved sessions found 61 distinct eligible inputs, all showing this same amount in one session. The combined corrections raised exact matches from 1/61 to 50/61. These sets overlap.

| Independent control | Result |
| --- | --- |
| 256 ordinary font renderings with changed digits and separators | Neither correction fired. |
| 288 matrix and seven-segment displays | The digit rule fired on seven matrix inputs. It fixed two digit sequences and broke two. Both losses removed a genuine lower-contrast digit despite exact agreement between the bright reference masks. |
| 432 font renderings of amounts, half with punctuation lowered by two pixels | The separator rule changed ten previously correct periods into commas on the lowered inputs. No changes on the 216 aligned inputs. |

Another 110 renders derived from two game crops included substitutions, additions, removals and the two unmodified controls. The combined rules improved exact lines from 4 to 67 there. The independent regressions exclude both rules from the installed build. Requiring byte equality of the original color strips also found no repeated strip on the three distinct target bitmaps. The source images, transcripts and probes are local-only.

Detector replay isolated the earlier loss of the unit. With the recorded settings, all five full scans reproduced their raw candidate counts and the field's boxes. On the two preceding and two following matched scans, the unit and amount occupied one connected region in the detector mask. On the trigger they occupied separate regions. The unit passed the minimum-size check and scored 0.558 against the configured 0.600 box cutoff. The amount scored 0.880 and reached the tracker on its own. The first full-width successor arrived 0.315 seconds later. In a controlled replay, erasing the unit removed its contour. Two substituted units each produced a combined box. Changing one digit while keeping the unit pixels intact produced a separate unit box scoring 0.686. Offline native OCR read the original rejected unit box correctly and misread the accepted unit box on the changed amount. Both fixed crops were byte-identical between the two source images when sampled at the same bounds. These are four edits of a single source. Numeric OCR correction alone cannot prevent the initial removal.

### Dim label removed on a proposed association

Four native OCR replays reproduced the same correct label across a 1.304-second gap in the published snapshots. The full detector sources for discovery and the scans immediately before, at and after removal show the same lettering over a changing background. At the trigger, a slightly tilted detector contour acquired a center shift during integer-grid expansion. The resulting box failed both fixed-anchor geometry checks and the label had no usable ink or glyph-core evidence. Dropping only the final source-pixel rounding still failed. The next full scan returned to compatible bounds 247 ms later. The pipeline published after the third agreeing OCR observation in the new generation.

Offline replay reproduced raw candidate counts on 206 full scans (8,287 boxes), including both page transitions. Two changes to the detector expansion passed the target's existing geometry check.

| Change tested | Effect on other inputs |
| --- | --- |
| Expand the fitted rectangle analytically | On six labels across 95 distinct sources, native OCR corrected 11 complete readings and broke six. |
| Restore only the rectangle center after expansion | Corrected two readings and broke none on those six labels. Of 1,098 raw box changes across all scans, 1,057 distinct isolated pairs were replayed, 16 were duplicates and 25 had neighboring boxes. The center change altered 68 transcripts. On ten inputs it added a spurious symbol to the same previously correct caption. One baseline matched the saved live engine input and transcript exactly. |

Keeping the original OCR crop and using the centered box only for geometry would still affect removal on changed text. Among 3,869 reciprocally unique raw-box comparisons against 45 published first-tab discovery anchors, the existing strict matcher gained 57 compatible pairs and lost zero. These counts describe geometry. In six controlled single-letter replacements on the trigger source, native OCR read all six new strings correctly. Centering also admitted one changed label which the installed geometry rejected. In separate controls on four backgrounds, each erased field disappeared from detection and both crop variants correctly read all 16 digit and punctuation edits. Neither expansion change qualifies for installation.

### Contradictions before same-frame detection completed

Eight of the 17 pre-navigation speculative removals had an exact engine input, a full detector replay on the same capture source and an isolated candidate. The installed OCR path reproduced all eight logged readings and engine-entry pixel hashes. On two unchanged labels, using the detector box from that same frame recovered the previous correct text. One speculative crop introduced punctuation and the other substituted a letter. Detection completed 47 and 36 ms after the respective invalidations. The other six detector crops did not recover the previous reading. Seven removals lacked a paired input or full source, and two were excluded for neighboring candidates. The replay did not measure how rescheduling OCR would affect the live queue or removal time. All source material and probes are local-only.

### Scheduling OCR during a full scan

Two unchanged labels disappeared from the recorded snapshots for 1.641 and 1.804 seconds. Their speculative OCR started 93 and 108 ms after full detection began. An isolated live-session replay used the previous and triggering source pixels, recorded rectangles and native Tesseract. Baseline OCR reproduced both engine-entry hashes and removed both translations. Deferring a published single-member's OCR until the same-source full scan completed reproduced both finalized crop hashes and kept both translations visible.

At the recorded detection durations (156 and 162 ms), replacing the label with a different value removed the old translation after 116–117 ms with normal scheduling and 180 ms with deferral. Erasing the label took 123–124 ms and 170–171 ms respectively. With a deliberately blocked detector, the old translation remained visible throughout the 400 ms block only in the deferred arm. On a single-letter substitution the old text cleared after 124 and 185 ms respectively. Both crops misread the new label. The timing control used recorded geometry and synthetic edits; it did not measure monitor presentation.

A replay of the actual outbound and return tab images used live detection and OCR with a local test translator. All 12 and five common published labels checked on the respective transitions cleared in both arms. On a synthetic menu with 28 neighboring labels, two runs of eight cycles per arm gave a 61–66 ms increase in median time to clear a direct word replacement under deferral. In the repeat run, median OCR queue waits for the two normal batches were 41 and 81 ms, compared with 94 and 99 ms for the deferred batches. Median recovery after the same label reappeared went from 3,183 to 3,147 ms in that run.

A separate comparison updated a pending OCR crop only when the detector had already finished on exactly that source. This could not affect either triggering read because both were already running. All 236 isolated baseline crops with different speculative and finalized bounds reproduced their saved engine-entry hashes and transcripts. Switching the pending crop changed 28 readings, including two verified correct-to-incorrect changes. One would contradict a label that was still published. On that same label, the same two rectangles exchanged roles on a later frame and the narrower crop read correctly both times.

Isolating the differing strips gave two distinct results. On the first trigger, flattening the two upper rows restored correct OCR at the original crop size and with the same recognition padding. On the second trigger, flattening the two left columns or copying the adjacent edge still gave the wrong text. Across both triggers and the later reversed pair, the native thresholded images had identical binary pixels throughout the common source rectangle. On the width-sensitive label, native line, word and all ten symbol boxes matched in source coordinates in both directions. Tesseract returned a different letter for the same box. Neither scheduling variant qualifies for the installed build. Inputs and experiments remain local-only.

### OCR sensitivity to two background columns

On two frames of one dim line, native OCR read the narrow window correctly and changed a letter when two background columns were added on the left. Moving those same columns to the right kept the first recording wrong and restored the second. Inverting the RGB channels failed on the triggering input and lost 32 previously correct narrow-window readings among 240 independently rendered lines.

With the original polarity, the first 240 independent lines gave 232 exact readings in each of four layouts. Moving the two columns made no difference. On 240 more tightly cropped renderings, including texture across strokes, 16 lines changed reading across the three equally wide arrangements (both columns on the left, both on the right, or one on each side). Adding both on the left changed four readings, fixing two and breaking two. All four shared the same binary pixels in the overlapping area, and two also retained all symbol boxes in source coordinates. A reverse-order replay reproduced the original readings for all 39 selected inputs.

One offline trial removed leading columns up to one background column before the first native foreground pixel, then fed the original color crop back through normal recognition. Both widths agreed on the wrong reading at the trigger. On the 240 tight lines with the two extra columns on the left, this fixed seven lines and broke six. Baseline OCR distinguished a period from a comma in two pairs where normalization produced identical readings. Keep these cases as recognition regressions.

### Short value misread without any change in bounds

A separate pre-navigation removal had a full source and a byte-exact engine input for both the last correct read and the contradiction. The same two-letter value was visible in the same rectangle. Native OCR reproduced the logged text on all 64 distinct source observations of that field before navigation. One was incorrect. Allowing the existing minimum-RGB background preparation on compact lines, while retaining its pixel checks, activated it on 23 observations and corrected the trigger. On 882 distinct independently rendered short inputs the rule activated on 224, fixing 104 complete readings and breaking 12. Ten of those losses removed a genuine trailing period or colon. Keep the wide-line restriction. All frames, transcripts, renderings and probe outputs are local-only.

### Copying zone and candidate pixels

The source checkout now copies a crop directly into its owned frame buffer. Packed rows use a contiguous copy. Crops with an offset or a larger source stride copy one row at a time. This removes one intermediate pixel buffer per delivered zone and per OCR candidate crop. Each of 206 saved full scans was placed at a nonzero offset in a padded test surface. Both builds reproduced every recorded zone hash. All 8,287 candidate crops matched their source rows, expected absolute coordinates and frame provenance in both builds, with alternating fresh and cached deliveries.

In two batches per build (144 measured crops per size and build), the median time to create a zone frame from an in-memory capture of the recorded size fell from 3.69 to 1.63 ms. Allocations per call fell from 29.46 to 14.73 MB. On a packed 2560 × 1440 zone the median fell from 3.19 to 1.40 ms. These timings start with pixels already in memory and exclude acquisition from the display. The allocation regression fails with the preceding crop implementation and passes with the installed build.

The offline live-session comparison used the synthetic menu with 28 neighboring labels, a real detector and Tesseract, three confirmations, 125 ms polling and a local translator. Each column pair compares eight cycles per build in alternating batches. Values are median milliseconds from the first source containing the change to the matching overlay snapshot.

| Transition | Checkout worker, before / after crop change | Packaged BMP worker, November 28 / December 4 assemblies |
| --- | ---: | ---: |
| Clear the old translation on a blank field | 90 / 88 | 100 / 106 |
| Restore a label after the field was blank | 3,159 / 3,143 | 3,183 / 3,169 |
| Clear the old translation on a direct word replacement | 426 / 410 | 426 / 416 |
| Publish the replacement | 1,498 / 1,493 | 1,520 / 1,509 |

The allocation reduction is repeatable. Recovery on this menu improved by about 14–15 ms across the two comparisons, with overlapping batch timings. Real-game stability and physical presentation still require owner verification. The local development update replaced only the Application and Infrastructure assemblies and symbols. The packaged worker's inventory checksum was stale and matched a historical revision. Its installed source matched HEAD and its executable script bytes stayed identical through the update. Four more synthetic-menu cycles using the installed assemblies and worker cleared and restored the expected translations without republishing the old value. The previous binaries and manifests are backed up locally. Runtime, models and the local contradiction-hold rollback marker were preserved.

### Detector transport and time to restore a translation

The source checkout now sends packed BGRA rows to a compatible detector worker through a per-request Windows memory mapping. Older workers still receive BMP input. The host retains the input until the response or cancellation drain finishes. The newer worker is available in the checkout. The installed development package retains the preceding worker and uses the BMP path.

On the owner run, 302 full-screen detector requests had a median duration of 117 ms. Writing the BMP took 18 ms and decoding it took 21 ms (separate medians). A paired GPU replay compared both transports on the same 206 saved full scans. All 8,287 ordered candidate boxes and confidence values matched exactly in each of two runs. Request medians fell from 81 to 51 ms and from 85 to 59 ms respectively. Seven synthetic rasters, including odd widths and varying alpha, also decoded to identical BGR bytes.

An offline live-session comparison used the real detector and Tesseract, a local test translator and a snapshot observer. With 125 ms polling and three confirmations, each transport ran eight cycles per layout in alternating batches. Times below are median milliseconds from the first source containing the change to the corresponding snapshot.

| Transition | One label, BMP / shared | Label with 28 neighbors, BMP / shared |
| --- | ---: | ---: |
| Clear the old translation when the field becomes blank | 97 / 66 | 104 / 79 |
| Restore the same translation when the field reappears | 3,212 / 3,196 | 3,134 / 3,187 |
| Clear the old translation on a direct word replacement | 414 / 434 | 467 / 431 |
| Publish the replacement | 1,499 / 1,549 | 1,541 / 1,514 |

After reappearance against a changing background in the crowded layout, first OCR started at 2.07 s with both transports. In the actual pre-navigation run, 36 entries returned under the same candidate ID. Their median absence was 1,814 ms. Median time from invalidation to the next OCR start was 536 ms. The median span between the three OCR starts supporting republication was 1,129 ms, with a 500 ms minimum interval between starts. The median delay from confirmation to translation publication was 0.5 ms, followed by 8.8 ms to the snapshot. The intervals overlap other work and their medians cannot be added to predict a new total. The faster transport reduced detector cost and cleared a blank field sooner on these controls. A consistent reduction in time to restore the overlay remains unverified.

A separate scheduler experiment on the same crowded layout kept the normal capture interval and the shared transport in both arms. Between captures, the harness also serviced ready work when a tracked OCR start was 500 ms old. Across eight cycles per arm, the median return time went from 3,142 to 3,128 ms. The median span between the first and third OCR starts was 1,016.1 ms with normal scheduling and 1,016.5 ms with the extra wake-ups. The two experimental batches added 186 and 181 wake-ups. Keep this experiment outside the product. Of the ten recorded association removals that returned under the same ID before navigation, the next OCR start came within 559 ms in every case. The two-second wait on synthetic rediscovery does not explain those ten gaps. No fresh owner recording was requested.

## November 22 owner checks

The owner reported a slight improvement on the cache build. On the unchanged first tab, 54 published results were removed before navigation. In 51 cases the area returned before the first transition, with a median snapshot gap of 1.77 seconds. No published result expired due to source age during this run. The earlier run had a larger cache burst. These observations do not establish how many removals the cache change prevented. A recurring failure involved an unchanged caption beside an icon. The later keyboard check verified hotkey binding separately.

## November 20 owner run and November 21 rollback

The final stopped report covers 154.356s on 2026-11-20 at 23:56–23:59 Moscow time; feedback and rollback were recorded on November 21. It used source 0300108's verified precommit binaries, hold enabled and protected capture. There were 53434 lifecycle events, with no dropped lifecycle or presentation events. Engine-input recording is separately bounded and is not assumed complete.

There were 110 distinct pending-hold episodes (duplicate observations collapsed by track/generation): 21 ended with validated agreement to the same confirmed version; 89 ended in removal: 26 timeout, 15 text-version change, 25 speculative contradiction, 21 candidate disappearance, 2 association changes. These are authority outcomes, not proof of 21 prevented visible flickers.

Across the run there were 198 removals of published results: 33 source expiry, 26 hold timeout, 23 association, 15 text-version change, 70 speculative contradiction and 31 candidate disappearance. The user traversed multiple menus. True scene changes must be separated from false removals before comparison; these totals are not 198 bugs or a controlled comparison with the preceding 121s run. At the time of the November 20 report, individual removals still awaited exact-source review. Earlier messenger occlusion must also be excluded from stationary-text comparisons.

## Next work and acceptance

1. Keep the split numeric field and its four controlled source edits as regressions alongside the ordinary-label and icon episodes. A remedy must preserve a real lower-contrast digit and distinguish lowered periods from commas. Retain the dim-label association and its changed-letter control. Keep the two same-source speculative errors and the reversed rectangle pair as regression controls. Retain the tight synthetic lines with width-dependent OCR and the compact-field controls with meaningful colored punctuation. A candidate must preserve the correct reading on the return tab and distinguish true single-character and punctuation changes at the normal OCR cadence.
2. Keep the source-expiry and geometry findings as regression controls. Check genuine character changes, including digits and punctuation, before changing recognition or association behavior.
3. The in-stage timer and isolated-word casing checks are complete. Revisit the key name when a current-source signal can distinguish a binding from an ordinary item outside the candidate crop. Require the paired menus, a genuine binding change and a role change with the same local pixels as controls. Keep the joint key/caption letter and dot substitutions and the repeated numerical misreading as separate controls.
4. After a concrete fix, validate unchanged menus, actual label changes, page transitions, capture loss, stop/restart and mixed-zone independence with protected capture. Do not ask the owner to watch every overlay or use recording-mode blanking as baseline flicker evidence.
5. Retain deferred native-memory attribution and cold-import investigation below. Revisit memory earlier for actual pressure/failures. Transferable packaging, signing and release acceptance remain #30; provider capture-loss acceptance remains #34 and official credential evidence #57.

Preserve source provenance, exact normalized text/groups, two-second freshness, three OCR slots, minimum 500ms per-track start spacing, cache/provider boundaries and raw geometry. Permitted relative anchor jitter does not prove semantic equality. Source/authority events and WPF callbacks do not certify monitor presentation.

## Historical implementation and validation records

The dated records below describe their own snapshots. Test counts, planned next runs and previous acceptance statements are historical; the summary above controls current disposition.

## Association implementation — November 2026

Explicit Horizontal/None/watermark-off single-line menus can now enter a separate OCR-confirmed association when bounded padding jitter fails the strict matcher. Entry removes the old translation and retires the OCR generation; fresh independent OCR must confirm the new authority. Fixed anchors, reciprocal uniqueness, source freshness, cache routing and late-result rejection remain required. Auto/Vertical, grouped and expanded-core paths retain their previous rules. See [ADR-044](../adr/README.md#adr-044) and the [implementation and validation record](../design/incremental-menu-regions-plan.md#ocr-подтверждаемое-сопоставление--2026-11-16).

Release build passed without warnings/errors; 1569/1569 tests and maintenance/docs checks passed. A local real-Tesseract replay on synthetic pixels restored confirmation under alternating detector boxes and handled changed text; detector/capture/provider/overlay were simulated. More OCR work completed instead of being cancelled, increasing replay CPU; this does not establish game performance. Real-menu visibility, CPU/queue behaviour and mixed-zone endurance remain open under #59.

The first owner game run exercised 25 associations and confirmed seven with three independent source frames each. Follow-up analysis separated keycap border noise from ordinary-label OCR changes. A narrow projection fix now lets short Latin OCR with edge brackets/bars reach the existing single-enclosed-glyph pixel check; it does not strip raw recognition, match arbitrary words as keys or accept multiple glyphs. Release build and 1588/1588 tests passed. Universal short-line padding was rejected after nine regressions on 144 synthetic controls. The next owner run exercised the fix: 128 top-left keycap OCR results and 104 of 124 top-right results projected no translation, with no published OCR invalidation in either area. Twenty slash-decorated results still passed through. Edge slashes now reach the same single-glyph check; Release build and 1603/1603 tests passed. A further 118-second owner run confirmed that all 29 slash-decorated single-key results were excluded. Decorated existing key names now have a separate contained-rectangle/matching-glyph-count check, tested on synthetic controls and sampled source crops; Release build and 1634/1634 tests passed. The next 123-second owner run verified this named-key path: all 109 decorated escape-key results were excluded and no published OCR invalidation remained in that keyboard-key area. Controller icon/text mixtures and ordinary-label OCR stability remain open. The owner requested a temporary capture-affinity switch for screen recording. It is now available in diagnostics while idle, resets on app restart and preserves OCR self-capture protection with a post-hide source boundary. Intentional capture gaps can appear in recordings; this mode changes timing and cannot establish baseline protected-mode flicker. Third-party recorder inclusion remains to be checked. See the validation record above.

## Current diagnostics and capture

The source includes automatic HDR/WCG capture with FP16-to-BGRA8 OCR tone mapping, ordinary OCR startup/failure diagnostics, and a persistent **Collect logs and diagnostics** master switch. The switch applies immediately to application/OCR logs, automatic crash/recovery and live reports, input recording and optional frame samples. Explicit manual report export remains available when collection is disabled. See the [user guide](../user-guide.md) for defaults, storage limits and cleanup, and [HDR checks](../testing/hdr-capture.md) for capture limitations.

Diagnostic schema 2 adds invalidation reasons and translation state before removal, OCR queue/scheduler samples, ambiguous geometry matching, publication identifiers and bounded WPF presentation events. Capture sample logging records save/limit/error outcomes. Correlate `OverlaySnapshotId` using the [maintenance workflow](../testing/maintenance-and-live-smoke.md); a Rendering callback precedes composition and cannot prove monitor presentation. These changes improve investigation and do not establish a fix for overlay disappearance. Fresh current-build reproduction and live acceptance remain open under #59.

Local development packages may be refreshed before the source commit is created. An embedded Git hash or an older package manifest alone therefore cannot certify the current executable payload; follow the build-provenance checks in the maintenance workflow. Historical validation totals below apply only to their dated runs.

## Background OCR initialization (ADR-037 / #59)

The shell now starts one shared background detector initialization and displays a localized banner above the profile title: real library/model stage, indeterminate spinner and elapsed time, then a ready checkmark and frozen total duration, or failure/retry. Slow startup is not killed by a five-second elapsed limit; frames submitted during preparation return a controlled unavailable result without cancelling or duplicating initialization. Shutdown cancels and joins initialization. Missing CUDA/runtime and process failure remain nonfatal; explicit retry follows failure, with no CPU/provider/legacy fallback. The independent five-second detector request deadline and cancellation drain remain unchanged.

This corrects the adapter's old startup policy, not the cause of slow native loading. ADR-028 had already superseded the five-second cold enablement gate, and ADR-030 retained a readiness barrier. Current package versions match the preserved September manifest. A cold run on the local C: copy reached ready in about 10.3 s, versus 92.9 s on D: in the same sequential experiment; warm starts were approximately 3.4–3.8 s. These measurements are same-host diagnostic evidence, not a general disk benchmark or proof of antivirus causality. The owner subsequently confirmed the cold-start banner at 10.3 s and working translation/overlay on 2026-11-02. This is brief manual acceptance; extended live-game acceptance remains open.

2026-11-02 validation: Release build and self-contained publish passed; regression tests 1,424/1,424; three Python startup-protocol tests passed. The historical two Windows PowerShell fake-worker failures did not reproduce in this run; their timeouts/assertions were not relaxed. Native smoke passed two worker lifecycles with two detector/Tesseract requests each, followed by shutdown, and the packaged Tesseract smoke passed. No-CUDA/driver/crash cases are synthetic fault evidence, not validation on a physical non-NVIDIA host. Reports, TRX files and test binaries remain ignored local outputs, not public fixture dependencies. The current package is an owner-test development output, not release acceptance under #30.

## Included implementation

- Bounded detector requests, cancellation/drain recovery and opt-in numeric timing diagnostics.
- Per-zone capture/detector failure isolation, recovery and visible degraded state.
- Menu-owned OCR/text state without retaining menu frames in the legacy optimization cache.
- Suppression of identical final overlay publications while preserving immediate invalidation and geometry changes.
- Conservative source-pixel recognition margins and description grouping, without changing detector identity or raw OCR coordinates.
- Pixel-evidence filtering of isolated keycaps and star ratings from translation projection; raw OCR remains available locally.
- Fixed-anchor geometry matching with bounded ink/core evidence for small detector padding variations.
- Regression coverage for mixed menu/dialogue zones, late work, cancellation, recovery and scheduler fairness.

Exact normalized text comparison, source provenance, two-second freshness, three outstanding OCR leases and provider/cache boundaries remain unchanged. No screenshot-specific coordinates or replacement dictionary are introduced.

## Current priorities

1. Remaining brief disappearance/reappearance of translated overlays. Known geometry cases were improved offline; full live stability is not established. Fresh owner observations and current-build lifecycle evidence are needed to distinguish detector loss, changing OCR and presentation failures.
2. Unstable recognition of textured descriptions and unresolved decorative-emblem false positives. Rejected preprocessing and topology experiments are not shipped.
3. Native detector cold import remains slow/variable. The new background lifecycle avoids repeated startup timeout kills; it does not establish or fix the system-level loading cause.
4. Memory investigation is deferred by owner decision until overlay stability is addressed. An eight-minute fixed-frame OCR probe completed 21,504 calls without execution errors but showed approximately 2.86 MiB/min late private-memory growth after GC, with stable GC committed memory. This is an offline observation, not a demonstrated unbounded leak or normal-game rate. Resume earlier if actual memory pressure or related failures occur.
5. Real mixed-zone capture/overlay endurance and later legacy cleanup remain open.

## Evidence and delivery limits

The recovered Windows environment passed a Release build with zero warnings/errors and 1,414/1,414 regression tests using process-only PSExecutionPolicyPreference=Bypass for Windows PowerShell fake workers. Both Detector_RequestDeadlineRetiresSilentWorkerAndAllowsRecovery variants passed in that environment; this does not constitute a permanent harness fix. No production timeout or tests were changed.

The owner confirmed the synthetic-source capture/OCR/translation/overlay smoke test, including positioning, blank/restore and stop/start. Session diagnostics corroborate three recognized/translated items, empty overlay snapshots and restoration, and a hidden overlay after stopping. This is local-only evidence for that scenario, not full game/endurance acceptance. That earlier smoke preceded ADR-037; its startup timeout is historical and no longer describes the current background initialization policy.

The current local Release build output contains copied Python/packages, detector model and tessdata, without runtime junctions or old-location dependencies. Preserved runtime versions were not changed or downloaded again. Ordinary build/publish does not assemble the full OCR payload; use the existing [packaging script](../../tools/build-track-d-opt-in-release.ps1). The restored build output is not an approved transferable release. Signing, archive delivery, recovery/offline-host gates and explicit release approval remain tracked separately in issue #30.

Private screenshots, OCR/translation transcripts, runtime models, diagnostic logs, local harness outputs, profiles and binaries are excluded from this source update. Public regression fixtures use synthetic content. GitHub Issues remain the delivery source; this document records the implementation and unresolved limits without publishing owner materials.

## Owner verification — 2026-11-02

The owner confirmed translation and overlay on the current development build. A selective local diagnostic review of two live sessions at 19:33–19:36 Moscow time found 100/199 completed capture/detection cycles, zero session restarts, no final translation failure, 10/25 overlay publications and 3/11 final text elements, followed by normal application shutdown. One translation wait warning reached 5,012 ms (3,435 ms queued); translation completed without a provider failure. These are aggregate observations from a brief manual check, not endurance or release acceptance. Diagnostic logs and their OCR/translation content remain private local-only evidence.


## Temporary capture-affinity control — 2026-11-17

The owner explicitly requested a recording switch after noting that ordinary Windows recordings omit the protected overlay. The implementation is opt-in, session-only, idle-only and separate from log collection. Release build passed with zero warnings/errors; 1639/1639 tests passed, followed by the focused native WPF affinity/hide/restore checks after strengthening that test. Maintenance/docs checks passed. Runtime/model, profiles, default capture and provider/cache configuration were not changed. See the [recording workflow and limitations](../testing/maintenance-and-live-smoke.md#temporary-overlay-recording). Real recorder verification remains open; no claim of unchanged recording-mode cadence or real-game flicker acceptance is made.


The owner identified the cyan top-left message panel during recording. It was populated by positioning DebugMetricLines even with debug overlay disabled; these messages are not runtime exceptions. The floating message panel has been removed from the overlay view. Raw snapshot diagnostics and exported placement warnings remain available; translation, masks and optional OCR debug boxes are unchanged.


## Menu font-fit follow-up — 2026-11-18

The supplied recording confirms capture of translations and removal of the cyan message panel. Global blank intervals are expected in recording mode and do not establish protected-mode flicker. Separate visible truncation led to a font-fit audit: the owner's selected zone used fixed 16 bold text with AutoFontSize disabled. Menu auto sizing also incorrectly reserved expanded-dialogue vertical padding; it now uses the existing menu overflow allowance consistently. Fixed-font rendering, source bounds, masks, other layouts and confirmation authority are unchanged.

Three real-WPF regression cases verify the largest fitting menu size at three geometry scales. Release build passed with zero warnings/errors; 1643/1643 tests passed. Local reconstruction of 88 unique single-block logged cases found 80 overflow warnings with fixed size and 10 with automatic sizing. The correction increased automatic size in 72 cases, reduced none and added no warnings; 11 cases now reach the minimum, versus 44 before. These are measurement results using logged OCR bounds, not exact reconstruction of every grouped/positioned overlay or a readability assessment. Private inputs, text and harness outputs stay ignored under work/video-review-20261117/fit-probe.

The current local test profile is prepared with AutoFontSize enabled after preserving a private backup. No profile defaults or migrations change. Small frames and false icon recognitions remain open. The owner's current acceptance priority is disappearance/reappearance on unchanged text; further font/readability work is deferred. Performance/runtime/provider/release acceptance is not claimed. Application AGENTS was clarified; UI ownership contracts are unchanged.

## Unchanged-text disappearance follow-up — 2026-11-18

The next owner recording and its local capture samples reproduce changing OCR on a visually unchanged menu label over an animated background. Lifecycle evidence separately records published-text contradictions, geometry removal and source expiry; recording-mode hide/restore does not explain all disappearances. Two contradiction-to-next-translation-publication intervals on the same label were about 1.77 s and 1.13 s. These are pipeline intervals, not exact monitor presentation times. No text dictionary, tolerance in text comparison, delayed revocation or freshness extension is introduced.

Tesseract now supplies a recognition-only margin for explicit horizontal, unprocessed single menu lines whose detector member occupies the entire crop and whose foreground contrast reaches an outer edge. The line must be at least three times as wide as tall; input work is bounded to one million pixels. The margin is one quarter of the transverse crop extent and uses the median border luminance. Source pixels/provenance are preserved, and recognized blocks/words are mapped back into the original crop. Already separated text, Auto/Vertical, grouped/context crops, manual/adaptive preprocessing and other content modes retain their paths. This is a bounded missing-margin correction within the existing recognizer; it does not expand masks or detector geometry. Tesseract documents [missing-border recognition limitations](https://github.com/tesseract-ocr/tessdoc/blob/main/ImproveQuality.md#borders).

Validation: zero-warning Release build and 1658/1658 tests, including 15 margin/coordinate/route regression cases. Native offline replay on nine source crops improved exact recognition from 2 to 5; four still fail. On synthetic controls, tight crops improved from 99/144 to 136/144 without regressions, while crops with existing margins remained 142/144. Another 72 Russian/Japanese/Chinese controls improved from 38 to 64 without regressions. All returned geometry stayed within the source; unchanged multilingual text retained identical block bounds. General unconditional padding was rejected because it regressed controls. Native median recognition latency in these sequential local probes did not show a material increase (tight controls 33.9 to 32.5 ms; nine source samples 33.9 to 36.3 ms); this is not a game CPU/RAM or endurance measurement.

Private capture crops, transcripts, recordings, native harnesses and comparisons are ignored local-only outputs under work/video-review-20261118. No new profile/settings/runtime/model changes are required. Infrastructure AGENTS documents the new recognition margin; Application/UI ownership contracts are unchanged. Real-game verification must target disappearance on unchanged labels with recording off; geometry/expiry cases, remaining OCR mistakes and mixed-zone endurance remain open in #59. The correction is partial and does not establish flicker acceptance.

## Protected-mode follow-up and chromatic texture — 2026-11-19

The owner completed a 125-second protected-mode run, briefly traversing two intermediate pages. Recording was off and there were no capture hide/restore events. Intermediate page changes were separated from stationary-page analysis. The previously unstable top-row label produced 94 identical OCR observations on the first stationary page, but another stationary page still exposed ordinary-label substitutions and a separate detector disappearance. This confirms that recording gaps are not the sole cause; it is not overall flicker acceptance or a controlled before/after timing comparison.

Twelve saved crop reconstructions matched capture delivery timestamps and reproduced their logged OCR, including three errors. Small chromatic background cells contaminated thin neutral text. The existing single horizontal, unprocessed, full-member recognition route now has a bounded preparation before its margin: require neutral brightest common-channel pixels, a dark border, chroma without prominent outliers, coverage between 8% and 40%, and at least eight disconnected chromatic components each no larger than a quarter of the transverse extent. It then derives a grayscale image from the minimum RGB channel. Prominent colored punctuation, long colored strokes, light backgrounds and unsupported routes retain their path. Pixel work remains capped at one million input pixels. Original request pixels, provenance, source geometry and all immediate invalidation/freshness rules remain unchanged; no additional OCR call or text substitution is introduced.

Native verification on 488 cases found no correct-to-incorrect regressions: the 12 matched crops improved from 9 to 12 correct, 96 synthetic color/text/punctuation cases from 56 to 60, and 11 sampled colored captions stayed correct. The earlier 297-case margin suite and 72 multilingual controls retained their scores. All returned block/word bounds remained within source crops. These are finite local probes, not a general OCR accuracy guarantee. Across the 12 matched crops, preparation alone took median 0.058 ms, max 0.089 ms and at most about 79 KB allocated per call in a warm local probe; native end-to-end medians varied by sample set (matched crops 36.7 to 40.6 ms). Actual game CPU/RAM and stability still require live verification.

Release build has zero warnings/errors; 1675/1675 tests pass, including 17 chromatic-texture regressions. Infrastructure ownership instructions are updated; Application/UI contracts, profile, runtime/model versions and styling are unchanged. Private frames/transcripts, synthetic probe inputs, native comparisons and timing evidence are ignored local-only outputs under work/live-review-20261118-1923. Geometry losses and source-expiry gaps remain open; the next owner run checks unchanged-label disappearance on the same pages with recording off, without requiring the owner to track individual overlays.


## Fresh cached association and rollback — 2026-11-19

Owner-approved ADR-045 enables the existing provisional association for a fresh strictly newer same-source cached delivery. First transition still clears translation and authority; independent OCR confirmation and all fixed-anchor/expanded-core/uniqueness guards remain. Application defaults to the old behavior; product live timing opts in unless the local menu-cached-association.disabled flag exists beside the executable. Stop translation, create the flag, then start translation to roll back; remove the flag to re-enable. Diagnostics record the actual run option. Private investigation outputs remain ignored local-only under work/live-review-20261119-0738. First-transition gaps, OCR errors and real-game acceptance remain open; this is not blanket retention of missing labels.

Validation: zero-warning Release build, 1679/1679 tests (four new enabled/rollback and same/changed-text cases), maintenance tooling and docs checks passed. These checks do not replace live acceptance.

## Preserve pending OCR position across speculative suppression — 2026-11-19

A protected transition run retained a published-label expiry despite normal detector timings. Its pending wait restarted without an intervening OCR start or visual renewal. The speculative unchanged-pixel path clears pending work before detection; if the detected crop then differs, re-offering OCR previously assigned a new FIFO position without renewing authority. The scheduler now suppresses the crop while preserving the unfulfilled request position. Validated visual renewal, actual dispatch, expired pending source and retired tracks release the position. It cannot start suppressed work or extend text freshness. No priority-by-text rules, additional concurrency, profile changes or OCR preparation changes are introduced.

A regression reproduced the old ordering failure before the fix; focused scheduler tests cover resumed ordering, suppressed work, current replacement pixels, fulfilled/expired positions and existing fairness/cancellation rules. Private source timelines remain ignored local-only under work/live-review-20261119-0809. This addresses one queue defect; OCR contradictions and real-game stability remain open. Deliver as a separate commit with a backup of the preceding package so rollback preserves ADR-045.

Validation: zero-warning Release build, 1682/1682 full-suite tests including three new scheduler cases, maintenance tooling and docs checks passed. Live validation is still required.

## Exact OCR inputs for remaining failures — 2026-11-19

Owner requested more frequent screenshots. Full capture minimum interval is250ms. Successful OCR calls additionally enqueue exact engine-entry pixels, settings/hints/source provenance and raw recognized blocks. Engine-internal transformations require the same engine build/models. Both engines share a bounded32-input/16MiB queue, separate min(256MiB, configuredFramesMiB) disk budget and20000-input cap per process. Disable/stop, queue limits and storage failures can leave gaps; bounded local diagnostics report losses/failures. No OCR/authority/queue-order algorithm changes. Private evidence remains local-only; existing fixes and rollback remain available.

Validation: zero-warning Release build and1689/1689 tests, including recording cadence, concurrent per-input hashes/settings/results, collection gates/generation, storage failure, oversize/cancellation and both engine registrations. Maintenance and documentation checks passed. Real-game disk/CPU impact remains to be measured; diagnostic sampling is bounded, not lossless.


## Preserve established OCR cadence across association — 2026-11-20

A provisional association previously restarted the visual-quiet wait even when the existing region had already established periodic recognition on a moving background. Restart now creates a new generation while retaining only the established periodic flag and last-start time. Pending pixels, queue position, source history, accepted OCR and text authority are not inherited. The 500ms start interval, three active slots including cancelled work, two-second freshness, fixed geometry guards and independent new-text confirmation remain required. Ordinary registration after disappearance/context change remains unchanged.

The deterministic moving-background regression fails under the former pipeline and passes with the fix for both unchanged and changed text. Scheduler tests cover cadence, minimum start interval, unpromoted quiet tracks, discarded pending frames, retired-slot accounting and stale-source rejection. This targets time to reconfirm after association, not OCR spelling errors or removal prevention. Deliver separately with the previous installed package backed up; rollback restores that package without removing earlier queue/diagnostic fixes. Real-menu improvement remains unverified until an owner run.

Validation: Release build with zero warnings/errors;1694/1694 tests passed, including five new cases. Maintenance tooling, documentation links and staged publication checks passed. UI/real-game performance remains pending; a preceding-package backup provides rollback.


## Reuse native initialization for validated menu OCR — 2026-11-20

The latest owner run kept the three OCR leases occupied for at least95%of the measured session; changing queue order alone cannot remove that service demand. Native profiling isolated repeated model initialization as a substantial cost. The adapter now retains up to three exclusively borrowed Tesseract instances only for eng, explicit Horizontal, StaticMenu, None preparation and SingleLine segmentation. Each call clears adaptive classifier state. Other routes keep their existing per-call initialization. Success returns the instance; faults/cancellation discard it. Model file metadata changes replace it, and adapter shutdown disposes idle instances while outstanding borrowers dispose on return. No additional OCR passes, slot count changes, identity relaxations or text-authority changes.

Private offline evidence under ignored work/live-review-20261119-2258 compares405 saved engine inputs through the full production recognizer. Fresh/reused instances reproduce the same405texts, blocks and words, including the logged outputs. With three concurrent calls, all405outputs also match; median observed call time37.8ms fresh versus9.1ms reused on this host. Sequential comparison32.3ms versus9.0ms. These are offline observations, not an end-to-end or real-game acceptance claim. The primary Tesseract FAQ recommends clearing adaptive state when reusing instances; library/global parallelism limits remain unchanged. A separate preceding-package backup provides rollback. Real-menu queue, expiry, memory and visibility validation remains pending.

Validation: zero-warning Release build,1706/1706 tests, maintenance and documentation checks passed. Twelve added cases cover route exclusions, exclusive reuse, failure discard, model replacement, disposal while borrowed and creation failure. See the [Tesseract reuse FAQ](https://github.com/tesseract-ocr/tessdoc/blob/main/FAQ.md) for adaptive-state guidance.

## Bounded contradiction experiment (ADR-046) — 2026-11-20

Historical record of the November build. The owner rejected the experiment after the game run and requested its removal from source on December 5.

The owner approved retaining an already published translation through the first nonempty OCR contradiction for at most750ms, bounded by existing two-second source freshness. A second distinct newer contradiction, empty OCR, loss or geometry reassociation still clears immediately. Only a newer agreeing, detector-validated OCR result cancels pending. The existing geometry matcher permits bounded relative jitter; no fixed OCR grid is introduced. Scope is single-member Horizontal StaticMenu with None preparation and watermark Off. Visual reuse cannot suppress the next normal OCR while a contradiction is pending.

This can delay removal of genuinely changed text; real-game improvement remains unverified. The local marker menu-contradiction-hold.disabled beside the executable disables the experiment at the next live start without rolling back prior fixes. Application defaults false; the UI captures and exports its opt-in. Deterministic tests exercise the state machine and final pipeline snapshots. Source reports and research remain ignored local-only evidence. Next acceptance must include unchanged menu labels, genuine label changes and menu transitions, with overlay recording off.

Validation: zero-warning Release build,1724/1724 tests passed (18 added cases), maintenance tooling and documentation checks passed. The package retains a separate preceding-build backup. Real-game acceptance remains pending; passing pipeline snapshots do not certify physical monitor presentation.
