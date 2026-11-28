# Blender background script: blender --background X.blend --python Tools/export_woodland.py -- <Animal> <out.json>
import bpy,sys,json,re
from mathutils import Vector
animal,out=sys.argv[sys.argv.index("--")+1:][:2]
# (headPivotY, headPivotZ) of the scene rig, root space
HP={"Rabbit":(.725,.43),"Squirrel":(1.13,.12),"Hedgehog":(.335,.336)}[animal]
TAILP=(0,.3,-.32)
objs=[o for o in bpy.context.scene.objects if o.type=="MESH"]
def ctr(o):
    pts=[o.matrix_world@Vector(c) for c in o.bound_box]
    lo=Vector([min(p[i] for p in pts) for i in range(3)]);hi=Vector([max(p[i] for p in pts) for i in range(3)])
    return lo,hi,(lo+hi)/2
def side(o):return 1 if ctr(o)[2].y>0 else -1   # +1 = Blender left = Unity -x = "Left"
def part(o):
    pn=o.parent.name if o.parent else ""
    n=o.name.lower()
    if pn=="TailPivot":return "Swept Tail"
    if pn=="LeftEarPivot":return "Left Ear"
    if pn=="RightEarPivot":return "Right Ear"
    if "mouth" in n:return "Jaw"
    if animal!="Hedgehog" and pn in("RightForelegPivot","RightWristPivot"):return "Gesture Paw"
    if pn=="HeadPivot" or n.startswith("head"):return "Face"
    return "Body"
parts={o.name:part(o) for o in objs}
head=[o for o in objs if o.name.lower().startswith("head")][0]
# overall extents
allpts=[o.matrix_world@Vector(c) for o in objs for c in o.bound_box]
minz=min(p.z for p in allpts)
hlo,hhi,hc=ctr(head)
s=HP[0]/(hc.z-minz)
def U(p):  # blender world -> unity root space (scaled, grounded, head centred on rig head pivot)
    return Vector((-(p.y-hc.y)*s, (p.z-minz)*s, (p.x-hc.x)*s+HP[1]))
def grp(name):return [o for o in objs if parts[o.name]==name]
def box(name):
    ps=[U(o.matrix_world@Vector(c)) for o in grp(name) for c in o.bound_box]
    return Vector([min(p[i] for p in ps) for i in range(3)]),Vector([max(p[i] for p in ps) for i in range(3)])
H=Vector((0,HP[0],HP[1]))
piv={"Body":Vector((0,0,0)),"Face":H}
rep={}
lo,hi=box("Jaw");piv["Jaw"]=Vector((0,(lo.y+hi.y)/2,lo.z));
for nm in ("Left Ear","Right Ear"):
    if grp(nm):
        lo,hi=box(nm);piv[nm]=Vector(((lo.x+hi.x)/2,lo.y,(lo.z+hi.z)/2))
if grp("Gesture Paw"):
    lo,hi=box("Gesture Paw");piv["Gesture Paw"]=Vector(((lo.x+hi.x)/2,hi.y,(lo.z+hi.z)/2))
if grp("Swept Tail"):piv["Swept Tail"]=Vector(TAILP)
res={}
mats={}
import colorsys
def tex_of(m):
    if m and m.use_nodes:
        for nd in m.node_tree.nodes:
            if nd.type=="TEX_IMAGE" and nd.image:return nd.image
img_cache={}
def pix(img):
    if img.name not in img_cache:
        img_cache[img.name]=(img.size[0],img.size[1],list(img.pixels))
    return img_cache[img.name]
def samp(o,me,t,img):
    w,h,px=pix(img);uv=me.uv_layers.active.data
    u=sum(uv[l].uv[0] for l in t.loops)/3;v=sum(uv[l].uv[1] for l in t.loops)/3
    x=min(w-1,max(0,int((u%1.0)*w)));y=min(h-1,max(0,int((v%1.0)*h)));i=(y*w+x)*4
    return tuple(px[i:i+3])
Q=0.09
def srgb(c):return tuple(((x+0.055)/1.055)**2.4 if x>0.04045 else x/12.92 for x in c)
for o in objs:
    pn=parts[o.name];me=o.data;me.calc_loop_triangles()
    d=res.setdefault(pn,{})
    mw=o.matrix_world
    for t in me.loop_triangles:
        slot=me.polygons[t.polygon_index].material_index
        m=o.material_slots[slot].material if slot<len(o.material_slots) else None
        mn=re.sub(r"[^A-Za-z0-9]+"," ",m.name).strip() if m else "Default"
        img=tex_of(m)
        if img and o.data.uv_layers.active:
            lin=samp(o,me,t,img);q=tuple(round(x/Q) for x in lin)
            mn=mn+" "+"".join("%02d"%k for k in q)
            if mn not in mats:mats[mn]=tuple(min(1,k*Q) for k in q)
        elif m and mn not in mats:
            c=(0.5,0.5,0.5)
            if m.use_nodes:
                for nd in m.node_tree.nodes:
                    if nd.type=="BSDF_PRINCIPLED":c=tuple(nd.inputs["Base Color"].default_value[:3])
            else:c=tuple(m.diffuse_color[:3])
            mats[mn]=c
        a,b,c3=[U(mw@me.vertices[i].co)-piv[pn] for i in t.vertices]
        n=(b-a).cross(c3-a)
        if n.length<1e-12:continue
        n.normalize()
        d.setdefault(mn,[]).append({"v":[list(a),list(c3),list(b)],"n":list(n)})
json.dump({"animal":animal,"scale":s,"pivots":{k:list(v) for k,v in piv.items()},"parts":res,"materials":mats},open(out,"w"))
print("REPORT",animal,"scale",round(s,3),"height",round((max(p.z for p in allpts)-minz)*s,2))
for k,v in piv.items():print(" pivot",k,[round(x,3) for x in v])
for k,v in res.items():print(" part",k,sum(len(x) for x in v.values()),"tris",len(v),"mats")
