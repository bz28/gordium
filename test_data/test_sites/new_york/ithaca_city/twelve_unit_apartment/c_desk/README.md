# A U-shaped reception desk in LIVING (104-4): its inside is the most remote floor

Recorded for the curved-face PR (#414), 2026-12-02, in Revit 2027.4 with signed builds. A copy of the twelve-unit
building's marked model got one solid in Casework: a U-shaped reception desk 3 ft high. Its curve is the south half of a
ring round (197, 65.5), outer radius 3.5 ft and inner 2.5 ft. Its arms run north to 68.5, and its east half stands in the
east wall. Staff stand inside the U. A temporary script, never committed, placed the desk. The reading was each build's
own.

Each file is one room of the read (`Read inside`'s interior description). LIVING (104-4) is kept with its floor and
obstructions as read. Its corridor door (D04) is made an exit to the outside, so the room's escape route can be measured
on its own.

| File | Build | The desk read as | Travel figure | Most remote sample |
|---|---|---|---|---|
| `living_104_4_main.json` | main 16c0087cf | the hull of its top's curve starts (17.8 sq ft, the inside covered), and its curved sides' hulls | 38.64 ft | (199.5, 66.5), beside the east wall |
| `living_104_4_curved_face_pr.json` | the curved-face PR | its own outline (51 points, 10.8 sq ft); its upright curved sides add nothing | 39.19 ft | (197.55, 64.10), inside the U |

Under main the inside was covered, so it was never sampled. The figure came out 0.55 ft (6.6 in) short.
`packages/model_measurement/tests/test_routes_c_desk.py` checks both readings.
