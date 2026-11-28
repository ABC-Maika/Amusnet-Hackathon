# Run: blender --background --python Tools/blender_animals.py -- Tools/animals_lowpoly.json
# Builds faceted low-poly forest-council animals in Unity part-local space (+y up, +z forward).
import bpy, bmesh, json, sys, random
from mathutils import Vector, Matrix
out_path = sys.argv[sys.argv.index("--") + 1]
random.seed(7)
parts = {}

def put(part, mat, bm, M, jitter=0.0, center=None):
    c = M @ Vector((0, 0, 0)) if center is None else Vector(center)
    verts = {v.index: M @ v.co for v in bm.verts}
    if jitter:
        for i in verts: verts[i] = verts[i] + Vector([random.uniform(-jitter, jitter) for _ in range(3)])
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table()
    lst = parts.setdefault(part, {}).setdefault(mat, [])
    for f in bm.faces:
        a, b, cc = [verts[v.index] for v in f.verts]
        n = (b - a).cross(cc - a)
        if n.length < 1e-9: continue
        if n.dot((a + b + cc) / 3 - c) < 0: n = -n
        n.normalize()
        lst.append({"v": [list(a), list(cc), list(b)], "n": list(n)})  # reversed winding for Unity
    bm.free()

def sphere(part, mat, c, r, sub=2, jitter=0.012, rot=None):
    bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=1.0)
    M = Matrix.Translation(c) @ (rot.to_4x4() if rot else Matrix.Identity(4)) @ Matrix.Diagonal((*r, 1))
    put(part, mat, bm, M, jitter, c)

def cone(part, mat, base, tip, r1, r2=0.0, seg=6, jitter=0.0):
    base, tip = Vector(base), Vector(tip)
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=seg, radius1=r1, radius2=r2, depth=1.0)
    d = tip - base
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    M = Matrix.Translation((base + tip) / 2) @ q.to_matrix().to_4x4() @ Matrix.Diagonal((1, 1, d.length, 1))
    put(part, mat, bm, M, jitter)

def eyes(part, y, z, x=0.16, s=1.0):
    for sg in (-1, 1):
        sphere(part, "Eye", (sg * x, y, z), (.05 * s, .062 * s, .04 * s), 1, 0)
        sphere(part, "Glint", (sg * (x + .016), y + .024 * s, z + .024 * s), (.014 * s,) * 3, 1, 0)

def jaw(prefix, mat):
    sphere(prefix + " Jaw", mat, (0, -.005, .135), (.08, .04, .115), 1, .004)

# ---------------- RABBIT ----------------
P = "Rabbit Body"
sphere(P, "Rabbit", (0, .42, -.08), (.36, .4, .42), 2)
for s in (-1, 1):
    sphere(P, "Rabbit", (s * .27, .27, -.28), (.19, .25, .28), 2)
    sphere(P, "Rabbit", (s * .27, .05, -.12), (.1, .05, .24), 1, 0)
    sphere(P, "Cream", (s * .13, .05, .30), (.08, .05, .13), 1, 0)
sphere(P, "Rabbit Chest", (0, .46, .2), (.25, .33, .2), 2)
sphere(P, "Cream", (0, .34, -.50), (.12, .12, .12), 1, .01)
P = "Rabbit Face"
sphere(P, "Rabbit", (0, 0, .07), (.25, .22, .28), 2)
for s in (-1, 1): sphere(P, "Rabbit Chest", (s * .12, -.08, .18), (.13, .1, .13), 1, .006)
sphere(P, "Rabbit Chest", (0, -.06, .33), (.1, .08, .15), 1, .005)
sphere(P, "Eye", (0, -.015, .485), (.045, .035, .03), 1, 0)
eyes(P, .07, .19, .17)
jaw("Rabbit", "Rabbit Chest")
for side in ("Left", "Right"):
    P = f"Rabbit {side} Ear"
    sphere(P, "Rabbit", (0, .40, -.03), (.12, .45, .06), 2, .008)
    sphere(P, "Ear", (0, .38, .03), (.07, .36, .04), 1, .004)
sphere("Rabbit Gesture Paw", "Rabbit", (0, -.15, .05), (.08, .2, .1), 1, .006)
sphere("Rabbit Gesture Paw", "Cream", (0, -.31, .09), (.09, .05, .12), 1, 0)

# ---------------- SQUIRREL ----------------
P = "Squirrel Body"
sphere(P, "Squirrel", (0, .55, -.03), (.34, .55, .36), 2)
sphere(P, "Cream", (0, .56, .22), (.22, .38, .2), 2)
for s in (-1, 1):
    sphere(P, "Squirrel", (s * .26, .16, -.1), (.17, .16, .27), 1, .008)
    sphere(P, "Cream", (s * .15, .04, .22), (.08, .04, .13), 1, 0)
P = "Squirrel Face"
sphere(P, "Squirrel", (0, 0, .07), (.25, .24, .27), 2)
for s in (-1, 1): sphere(P, "Cream", (s * .12, -.08, .18), (.13, .11, .13), 1, .006)
sphere(P, "Cream", (0, -.07, .32), (.1, .08, .14), 1, .005)
sphere(P, "Eye", (0, -.03, .47), (.04, .032, .03), 1, 0)
eyes(P, .08, .19, .165)
jaw("Squirrel", "Cream")
for side in ("Left", "Right"):
    P = f"Squirrel {side} Ear"
    cone(P, "Squirrel", (0, -.04, 0), (0, .38, .01), .09, .02, 5, .004)
    cone(P, "Tail Shadow", (0, .38, .01), (0, .45, .02), .02, .0, 5)
sphere("Squirrel Gesture Paw", "Squirrel", (-.02, -.16, .09), (.07, .19, .1), 1, .006)
sphere("Squirrel Gesture Paw", "Cream", (-.02, -.34, .12), (.08, .05, .1), 1, 0)
P = "Squirrel Swept Tail"
chain = [((0.02,.2,-.34),.2),((.06,.5,-.62),.26),((.15,.9,-.78),.32),((.27,1.28,-.7),.34),((.34,1.55,-.45),.3),((.3,1.64,-.12),.22)]
for i, (c, r) in enumerate(chain):
    sphere(P, "Squirrel", c, (r * .9, r * 1.1, r), 2, .015)
sphere(P, "Tail Shadow", (.04, .75, -.45), (.12, .5, .1), 1, .01)
sphere(P, "Cream", (.3, 1.68, -.08), (.15, .16, .16), 1, .01)

# ---------------- HEDGEHOG ----------------
P = "Hedgehog Body"
sphere(P, "Hedgehog", (0, .30, -.30), (.46, .30, .60), 2)
sphere(P, "Quills", (0, .42, -.40), (.54, .38, .62), 2, .02)
random.seed(3)
for _ in range(70):
    th = random.uniform(-1.1, 1.1); ph = random.uniform(-.2, 3.1)
    import math
    n = Vector((math.cos(ph) * math.cos(th) * .54, math.sin(th) * .0 + math.sin(ph) * .38 * math.cos(th), -math.cos(ph) * 0))
    dirv = Vector((math.cos(th) * math.cos(ph), math.sin(ph) * math.cos(th) + .05, math.sin(th) * 1.0)).normalized()
    base = Vector((0, .42, -.40)) + Vector((dirv.x * .52, dirv.y * .36, dirv.z * .6))
    if dirv.y < .0 or base.y < .35: continue
    cone(P, "Quill Tips" if random.random() < .5 else "Quills", base - dirv * .05, base + dirv * random.uniform(.12, .2) + Vector((0, .03, 0)), .075, 0, 4)
for s in (-1, 1): sphere(P, "Muzzle", (s * .2, .04, .12), (.07, .04, .1), 1, 0)
P = "Hedgehog Face"
sphere(P, "Muzzle", (0, 0, .08), (.27, .2, .3), 2)
sphere(P, "Hedgehog", (0, .07, -.04), (.3, .17, .22), 1, .01)
cone(P, "Muzzle", (0, -.02, .2), (0, -.03, .44), .14, .045, 6, .004)
sphere(P, "Eye", (0, -.03, .45), (.05, .04, .04), 1, 0)
eyes(P, .06, .2, .16, .85)
jaw("Hedgehog", "Muzzle")

# gather and export
export = {name: {m: tris for m, tris in mats.items()} for name, mats in parts.items()}
json.dump(export, open(out_path, "w"))
print("PARTS", {k: sum(len(t) for t in v.values()) for k, v in export.items()})
