from pathlib import Path
from collections import defaultdict
from math import sin,cos,pi,sqrt,radians
import copy,json,re,struct,yaml

assets=Path("My project/Assets")
art=assets/"Art/Forest Council"
scene=assets/"Scenes/Forest Council Intro.unity"
def read(p):
 parts=re.split(r"^--- !u!(\d+) &(-?\d+)([^\n]*)\n",p.read_text(encoding="utf-8-sig"),flags=re.M)
 return parts[0],{int(i):(int(t),suffix,*next(iter(yaml.safe_load(v).items()))) for t,i,suffix,v in zip(parts[1::4],parts[2::4],parts[3::4],parts[4::4])}
class Compact(yaml.SafeDumper): pass
def mapping(dumper,v):
 return dumper.represent_mapping("tag:yaml.org,2002:map",v,flow_style=bool(v) and (set(v)<={"fileID","guid","type"} or set(v)<=set("xyzwrgba") or set(v)=={"serializedVersion","m_Bits"}))
Compact.add_representer(dict,mapping)
def write(p,h,d):
 p.write_text(h+"".join(f"--- !u!{t} &{i}{s}\n"+yaml.dump({n:v},Dumper=Compact,sort_keys=False,width=160) for i,(t,s,n,v) in d.items()),encoding="utf-8")
def guid(p):return re.search(r"guid: (\w+)",p.with_name(p.name+".meta").read_text())[1]
paths={guid(p):p for p in (art/"Animal Models").glob("*.asset")}
palette={p.stem:guid(p) for p in (art/"3D Materials").glob("*.mat")}
names={g:k for k,g in palette.items()}
def ref(name):return dict(fileID=2100000,guid=palette[name],type=2)
changes={
 "Rabbit":(.53,.376,.255),"Rabbit Chest":(.80,.675,.49),"Squirrel":(.80,.301,.092),
 "Tail Shadow":(.50,.165,.061),"Cream":(.95,.764,.48),"Hedgehog":(.61,.46,.312),
 "Muzzle":(.825,.657,.453),"Quills":(.34,.178,.102),"Quill Tips":(.53,.301,.167),
 "Eye":(.015,.01,.008),"Glint":(.97,.88,.72),"Ear":(.67,.393,.307),
}
for name,color in changes.items():
 p=art/"3D Materials"/(name+".mat")
 h,d=read(p)
 m=d[2100000][3]
 for entry in m["m_SavedProperties"]["m_Colors"]:
  for prop in ("_BaseColor","_Color"):
   if prop in entry:entry[prop]=dict(zip("rgba",(*color,1)))
 if name=="Eye":
  for f in m["m_SavedProperties"]["m_Floats"]:
   if "_Smoothness" in f:f["_Smoothness"]=.18
 write(p,h,d)

def add(a,b):return tuple(x+y for x,y in zip(a,b))
def sub(a,b):return tuple(x-y for x,y in zip(a,b))
def mul(a,b):return tuple(x*b for x in a)
def cross(a,b):return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])
def dot(a,b):return sum(x*y for x,y in zip(a,b))
def unit(a):return mul(a,1/sqrt(dot(a,a)))
def tri(a,b,c):
 n=unit(cross(sub(c,a),sub(b,a)))
 return [(a,n),(b,n),(c,n)]
def surface(a,b,c,o,dir):
 e=sub(b,a); f=sub(c,a); p=cross(dir,f); den=dot(e,p)
 if abs(den)<1e-8:return None
 s=sub(o,a); u=dot(s,p)/den; q=cross(s,e); v=dot(dir,q)/den; t=dot(f,q)/den
 return t if u>=0 and v>=0 and u+v<=1 and t>=0 else None
def lens(out, center, normal, width, height, depth, color, tilt=0, sides=10):
 x=unit(cross((0,1,0),normal));y=unit(cross(normal,x))
 u=add(mul(x,cos(tilt)),mul(y,sin(tilt)))
 v=add(mul(x,-sin(tilt)),mul(y,cos(tilt)))
 rings=[]
 for radius,offset in [(1,-.025),(.83,.006),(.44,depth*.77)]:
  rings.append([add(center,add(mul(normal,offset),add(mul(u,width*cos(2*pi*i/sides)*radius),mul(v,height*sin(2*pi*i/sides)*radius)))) for i in range(sides)])
 top=add(center,mul(normal,depth))
 for a,b in zip(rings,rings[1:]):
  for i in range(sides):
   j=(i+1)%sides
   out[color]+=[tri(a[i],b[i],a[j]),tri(a[j],b[i],b[j])]
 for i in range(sides):out[color].append(tri(rings[-1][i],top,rings[-1][(i+1)%sides]))

h,d=read(scene)
def data(id):return d[id][3]
rid=lambda v:v["fileID"]
flow=next(v for k,_,_,v in d.values() if k==114 and "animals" in v)
rr={rid(v["m_GameObject"]):v for k,_,_,v in d.values() if k==23}
transforms={rid(v["m_GameObject"]):i for i,(k,s,n,v) in d.items() if k==4 and not s}
def pos(i,x=None,y=None,z=None):
 for a,b in zip("xyz",(x,y,z)):
  if b is not None:data(i)["m_LocalPosition"][a]=b
def yaw(i,degree):
 data(i)["m_LocalRotation"]=dict(x=0,y=sin(radians(degree)/2),z=0,w=cos(radians(degree)/2))
 data(i)["m_LocalEulerAnglesHint"]=dict(x=0,y=degree,z=0)
rabbit,squirrel,hedgehog=flow["animals"]
root=lambda actor:rid(data(rid(actor["body"]))["m_Father"])
yaw(root(rabbit),125);yaw(root(squirrel),155);yaw(root(hedgehog),252)
pos(root(rabbit),x=-2.08,z=-.03)
pos(root(squirrel),x=-.26,z=1.30)
pos(root(hedgehog),x=1.64,z=.38)
pos(rid(rabbit["head"]),y=.725,z=.43)
pos(rid(rabbit["gesture"]),y=.41,z=.36)
pos(rid(hedgehog["head"]),y=.335,z=.336)
# Keep the new shorter rabbit's ears and head comfortably above the caption.
turn=flow["shots"][4]
for x in ("lookFrom","lookTo"):pos(rid(turn[x]),y=.89)
# The stump stays the meeting point, with enough clearance to show the squirrel's chest.
pos(rid(flow["groundedProps"][0]),x=.34,z=-.04)

def reshape(name,p):
 x,y,z=p; kind,part=name.split(" ",1)
 if part=="Face":
  if kind=="Rabbit":
   return (x*.91,y*.83-.045*max(0,z/.4),z*1.17)
  if kind=="Squirrel":return (x*.86,y*.945-.02*max(0,z/.4),z*1.12)
  return (x*(1-.18*max(0,z/.48)),y*.94-.028*max(0,z/.48),z*1.105)
 if part=="Body" and kind=="Rabbit":
  height=max(0,min(1,(y-.13)/.73))
  return (x*1.055,y-.105*height,z*(1.13 if z<0 else .98))
 if part=="Gesture Paw" and kind=="Rabbit":return (x*1.12,y+.034*max(0,min(1,-y/.38)),z*1.13)
 if part=="Swept Tail":
  upper=min(1,max(0,(y-.32)/1.1))
  return (x*1.07+.10*upper,y*1.06,z*(1+.15*upper)-.065*upper)
 if part=="Jaw":
  return (x*.8,y*.8+.012,z*(1.01 if kind=="Hedgehog" else 1.08)-.014)
 if part.endswith("Ear") and kind=="Rabbit":return (x*1.30,y*.96,z-.155*max(0,y)**1.13)
 return p
preview=[]
def ancestry(i):
 t=data(i); p=rid(t["m_Father"])
 if not p or not rid(data(p)["m_Father"]):return []
 return ancestry(p)+[t]
for k,_,_,m in d.values():
 if k!=33 or m["m_Mesh"]["guid"] not in paths:continue
 p=paths[m["m_Mesh"]["guid"]];name=p.stem;kind,part=name.split(" ",1)
 mh,md=read(p);mesh=md[4300000][3]
 go=rid(m["m_GameObject"]);rend=rr[go]
 vertices=[v[:3] for v in struct.iter_unpack("<6f",bytes.fromhex(mesh["m_VertexData"]["_typelessdata"]))]
 inds=[i[0] for i in struct.iter_unpack("<H",bytes.fromhex(mesh["m_IndexBuffer"]))]
 out=defaultdict(list)
 for sm,renderer_mat in zip(mesh["m_SubMeshes"],rend["m_Materials"]):
  color=names[renderer_mat["guid"]]
  start=sm["firstByte"]//2
  for i in range(start,start+sm["indexCount"],3):
   old=[vertices[j] for j in inds[i:i+3]]
   mid=tuple(sum(v[q] for v in old)/3 for q in range(3))
   if part=="Face":
    if color=="Glint" or (color=="Eye" and (kind!="Hedgehog" or abs(mid[0])>.09)):continue
    # Local orbital plates get fur-colored material. The muzzle keeps its pale plane.
    if kind!="Hedgehog" and color in ("Rabbit Chest","Cream") and mid[1]>=-.04 and abs(mid[0])>.115: color_face=kind
    else:color_face=color
   else:color_face=color
   out[color_face].append(tri(*(reshape(name,point) for point in old)))
 if part=="Face":
  faces=[tuple(v for v,n in t) for c,ts in out.items() if c not in ("Eye","Mouth","Glint") for t in ts]
  for sign in (-1,1):
   normal=unit((sign*.70,.10,.71))
   seed=(sign*(.17 if kind=="Hedgehog" else .171),.045 if kind=="Hedgehog" else .068,.228 if kind=="Hedgehog" else .202)
   origin=add(seed,mul(normal,.55)); direction=mul(normal,-1)
   hits=[t for a,b,c in faces if (t:=surface(a,b,c,origin,direction)) is not None]
   assert hits,kind
   center=add(origin,mul(direction,min(hits)-.003))
   size=.82 if kind=="Hedgehog" else 1.
   lens(out,center,normal,.074*size,.040*size,.027*size,"Eye",sign*.28)
   tangent=unit(cross((0,1,0),normal))
   lens(out,add(center,add(mul(normal,.025*size),add(mul(tangent,-.019*size),(0,.016*size,0)))),normal,.011*size,.009*size,.004,"Glint",sides=7)
   if kind!="Hedgehog":
    # Small nose on the same continuous face mesh.
    pass
 if part=="Face" and kind=="Hedgehog":
  pass
 if part=="Face" and kind!="Hedgehog" and "Mouth" in out:
  out["Eye"].extend(out.pop("Mouth"))
 points=[(v,n) for tris in out.values() for face in tris for v,n in face]
 lo=[min(v[j] for v,n in points) for j in range(3)];hi=[max(v[j] for v,n in points) for j in range(3)]
 bounds=dict(m_Center=dict(zip("xyz",[(b+a)/2 for a,b in zip(lo,hi)])),m_Extent=dict(zip("xyz",[(b-a)/2 for a,b in zip(lo,hi)])))
 raw=b"".join(struct.pack("<6f",*v,*n) for v,n in points);total=len(points)
 assert total<65536
 mesh["m_SubMeshes"]=[];offset=0
 for faces in out.values():
  count=len(faces)*3
  mesh["m_SubMeshes"].append(dict(serializedVersion=2,firstByte=offset*2,indexCount=count,topology=0,baseVertex=0,firstVertex=offset,vertexCount=count,localAABB=copy.deepcopy(bounds)))
  offset+=count
 mesh["m_LocalAABB"]=bounds
 mesh["m_VertexData"].update(m_VertexCount=total,m_DataSize=len(raw),_typelessdata="VertexBufferPlaceholder")
 mesh["m_IndexBuffer"]="IndexBufferPlaceholder"
 values=yaml.dump({"Mesh":mesh},Dumper=Compact,sort_keys=False,width=160)
 p.write_text(mh+"--- !u!43 &4300000\n"+values.replace("VertexBufferPlaceholder",raw.hex()).replace("IndexBufferPlaceholder",struct.pack("<"+"H"*total,*range(total)).hex()),encoding="utf-8")
 rend["m_Materials"]=[ref(c) for c in out]
 preview.append([name,ancestry(transforms[go]),[[*v,*n] for v,n in points],[len(a) for a in out.values()],list(out)])
assert len(preview)==16
write(scene,h,d)
shot=flow["shots"][0]
cam=[data(rid(shot[i]))["m_LocalPosition"] for i in ("cameraFrom","lookFrom")]
Path(".codex_intro_reference_preview.json").write_text(json.dumps([preview,changes,cam,shot["fieldOfView"]]))
print("Refined 16 scene meshes using concept proportions, color blocks, and inset almond eyes.")
