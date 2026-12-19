#! python3
"""Depth-tested lines (Ben, 2026-10-21: "On-screen lines respect depth in perspective (hidden behind solids); visible
in plan"), in Rhino 8, each claim asserted (the run fails loudly otherwise). Run in Rhino, not in CI: the rules are
tested in CI (packages/design_checker/tests/test_depth.py). A fresh feet document, GordiumStart on 106
Ithaca Rd's recorded lookup, the lot stated level, the house moved 6 ft away from the street (into the rear yard's
cautious band: a coloured piece for phase 2), Show on-screen labels on.
1. Top (plan): the lines go on top (the plugin's _on_top called with True), the yard dimensions drawn on screen.
2. Perspective, Shaded, the camera at the street looking at the house: no line goes on top; the yard dimensions are
   drawn in the model (draw_scene's _model_dimension), none on screen.
3. The pixels say so: along the rear yard's dimension (behind the house from the street), every sample the house
   hides (a ray from the camera hits the house first) is not the dimension's colour, and of the samples nothing
   hides at least half are (within 60 in each channel).
4. Front (elevation, Shaded): the height's dimension drawn in the model, depth-tested; the see-through envelope
   in front of it never hides it (at least 80 % of its pixels in its colour).
Two phases (the Rhino job at #31 e9b2a69: while a script runs, Rhino draws the house as wireframe even in Shaded,
so no face writes depth and every pixel claim would read a picture an architect never sees): this script sets up
and makes the claims that need no shading (1, 2), then returns; once Rhino has idled, depth_in_rhino_phase2.py
makes the pixel claims (3-7) on the shaded house and closes the document. Writes <temp>/gordium_depth/out.json
(phase 1's claims, then both) and frames/*.png."""
import json
import os
import sys
import tempfile
import traceback

import Rhino
import Rhino.Geometry as rg
import scriptcontext as sc
import System

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from test_docs_in_rhino import TestDocs, close  # noqa: E402
from test_docs_in_rhino import look_up_106  # noqa: E402

S = os.path.join(tempfile.gettempdir(), "gordium_depth") + "/"
WT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
os.makedirs(S + "frames", exist_ok=True)
log = {"claims": {}}


def claim(name, ok, detail=None):
    """Recorded, never stopping the run (every claim is reported; the run fails at the end if any did)."""
    log["claims"][name] = {"ok": bool(ok), "detail": detail}


def fresh_module():
    loaded = sys.modules.get("gordium_rhino")
    if loaded is not None:
        loaded.off()
    state = sc.sticky.setdefault("gordium_state", {})
    w = state.pop("worker", None)
    if w is not None:
        w.terminate()
    for name in ("gordium_rhino", "rhino_logic", "gordium_ui"):
        sys.modules.pop(name, None)
    state.clear()
    state.update({"repo": WT, "extra_paths": [], "auto_ok": True})
    app = WT + "/apps/rhino_plugin"
    if app in sys.path:
        sys.path.remove(app)
    sys.path.insert(0, app)
    import gordium_rhino
    return gordium_rhino


def redraw_spied(g, doc, view_name, capture=None):
    """One redraw of a view, recording the plugin's _on_top calls and which way each dimension was drawn."""
    seen = {"on_top": [], "screen": 0, "model": 0}
    real = (g._on_top, g._dimension, g._model_dimension)

    def on_top(d, on):
        seen["on_top"].append(bool(on))
        return real[0](d, on)

    def screen(*a):
        seen["screen"] += 1
        return real[1](*a)

    def model(*a):
        seen["model"] += 1
        return real[2](*a)
    view = doc.Views.Find(view_name, False)
    doc.Views.ActiveView = view
    g._on_top, g._dimension, g._model_dimension = on_top, screen, model
    bitmap = None
    try:
        view.Redraw()
        bitmap = view.CaptureToBitmap(view.ActiveViewport.Size)
        if capture:
            bitmap.Save(S + "frames/" + capture + ".png")
    finally:
        g._on_top, g._dimension, g._model_dimension = real
    return seen, bitmap


doc = None
handed = False
stale = sc.sticky.pop("gordium_depth", None)        # an earlier phase 1 never followed by its phase 2: its document
if stale is not None:                               # closed, so phase 2 never judges it (review of 9fa61de, F4)
    close(stale["doc"])
try:
    g = fresh_module()
    doc = TestDocs("depth").__enter__().open("Large Objects - Feet")
    # a lot known level (fall 0.0): the height is measured, so phase 2 has its dimension (with no ground looked up,
    # height needs review and has none: the sloped-lot fix)
    # (106's recorded lookup finds its real fall, 14.2 ft, and Draw applies the lookup's answer after the box's own
    # fields, so a ground_fall box override never reaches the facts: the lot is stated level after the start, then
    # checked)
    look_up_106(g, g.gordium_check)                      # GordiumStart: 106 Ithaca Rd looked up (recorded), drawn
    # (stated level, not only assumed: the starting house drawn on the sloping lot stands at 35'-0", the limit, and
    # on ground only assumed flat a height within 0.5 ft of a limit needs review and has no dimension, Z-01)
    g.save_facts(doc, dict(g.current_facts(doc), ground_fall=0.0, ground_assumed=None))
    g.run_check(doc, report=False)
    # 106's starting house keeps clear of the rear yard's cautious band, so it has no coloured piece for phase 2 to
    # hide (5, 6): the house moved 6 ft away from the street, into that band (its rear yard needs review, coloured)
    o = g.overlay()
    rear0 = next(line for line, text, _ in o.yard_dims if text[2:].startswith("Rear yard"))
    front0 = next(line for line, text, _ in o.yard_dims if text[2:].startswith("Front yard"))
    back = rear0.PointAt(0.5) - front0.PointAt(0.5)
    back.Z = 0
    back.Unitize()
    for x in g._buildings(doc):
        doc.Objects.Transform(x.Id, rg.Transform.Translation(back * (6.0 / g._scale(doc))), True)
    g.run_check(doc, report=False)
    g.set_labels(True)
    o = g.overlay()
    claim("the rear yard has a coloured piece (phase 2 hides it)", bool(o.encroach),
          [(info.get("row"), st) for _, st, info in o.encroach])
    claim("the sample is drawn with its yard dimensions", len(o.yard_dims) >= 4, len(o.yard_dims))

    frame = o.box if o.box.IsValid else doc.Objects.BoundingBox
    for name in ("Top", "Front"):                        # at working zoom: dimensions give way zoomed out
        doc.Views.Find(name, False).ActiveViewport.ZoomBoundingBox(frame)
    seen, _ = redraw_spied(g, doc, "Top", "1_top")
    log["top"] = seen
    claim("1 Top: the lines go on top", True in seen["on_top"], seen)
    claim("1 Top: the yard dimensions drawn on screen, not in the model",
          seen["screen"] == len(o.yard_dims) and seen["model"] == 0, seen)

    view = doc.Views.Find("Perspective", False)
    vp = view.ActiveViewport
    vp.DisplayMode = Rhino.Display.DisplayModeDescription.FindByName("Shaded")
    box = rg.BoundingBox.Empty
    for x in g._buildings(doc):
        box.Union(x.Geometry.GetBoundingBox(True))
    rear = next(line for line, text, _ in o.yard_dims if text[2:].startswith("Rear yard"))
    front = next(line for line, text, _ in o.yard_dims if text[2:].startswith("Front yard"))
    street = front.From if front.From.DistanceTo(rear.From) > front.To.DistanceTo(rear.From) else front.To
    away = street - box.Center
    away.Z = 0
    away.Unitize()
    eye = box.Center + away * (box.Diagonal.Length * 1.6) + rg.Vector3d(0, 0, box.Max.Z - box.Center.Z)
    vp.SetCameraLocations(box.Center, eye)               # at the street, looking at the house
    whole = rg.BoundingBox(box.Min, box.Max)             # the whole house and lot in frame, so the capture itself
    whole.Union(frame)                                   # shows the hiding (Rhino check of #31 at c174a2d)
    vp.ZoomBoundingBox(whole)                            # (keeps the direction, moves the camera back)
    elevation = rg.BoundingBox(whole.Min, whole.Max)     # Front: the house and the height's dimension beside it
    if o.height_dim:                                     # (on 106 it stands 4 ft past the house's side, outside
        elevation.Union(o.height_dim[0].BoundingBox)     # the house's own frame)
    elevation.Inflate(2.0 / g._scale(doc))
    doc.Views.Find("Front", False).ActiveViewport.ZoomBoundingBox(elevation)
    eye = vp.CameraLocation                              # the rays below start where the camera now is
    corners = [vp.WorldToClient(c) for c in whole.GetCorners()]
    size = vp.Size
    claim("2 Perspective: the whole house and lot in frame",
          all(0 <= c.X <= size.Width and 0 <= c.Y <= size.Height for c in corners),
          [(round(c.X), round(c.Y)) for c in corners])
    seen, bitmap = redraw_spied(g, doc, "Perspective", "2_perspective_shaded")
    log["perspective"] = seen
    claim("2 Perspective: no line goes on top", True not in seen["on_top"], seen)
    claim("2 Perspective: the yard dimensions drawn in the model, none on screen",
          seen["model"] == len(o.yard_dims) and seen["screen"] == 0, seen)

    front_vp = doc.Views.Find("Front", False).ActiveViewport
    front_vp.DisplayMode = Rhino.Display.DisplayModeDescription.FindByName("Shaded")
    doc.Views.Redraw()
    # handed to phase 2 (the camera as set: the rays start where it is)
    sc.sticky["gordium_depth"] = {"doc": doc, "g": g, "log": log, "frame": frame, "box": box, "rear": rear}
    handed = True
except Exception:
    log["trace"] = traceback.format_exc()
finally:
    json.dump(log, open(S + "out.json", "w", encoding="utf-8"), default=str, indent=1)
    if doc is not None and not handed:
        close(doc)
passed = sum(c["ok"] for c in log["claims"].values())
print("depth_in_rhino phase 1: %d of %d claims pass%s; now run depth_in_rhino_phase2.py" % (
    passed, len(log["claims"]), "" if "trace" not in log else " (stopped: see trace)"))
assert "trace" not in log, log.get("trace")
