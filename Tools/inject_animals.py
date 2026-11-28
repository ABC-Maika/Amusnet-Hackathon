# Writes Tools/animals_lowpoly.json into the Unity mesh assets + scene renderer materials. Run from repo root.
from pathlib import Path
import json,re,struct,yaml
src=Path(".codex_intro_reference.py").read_text()
# reuse helper definitions (read/write/Compact/guid/paths/palette/ref) from the original generator
ns={}
exec(src.split("changes={")[0].split("def guid")[0],ns)
exec("def guid"+src.split("def guid")[1].split("changes={")[0],ns)
read,write,Compact,paths,ref,scene=ns["read"],ns["write"],ns["Compact"],ns["paths"],ns["ref"],ns["scene"]
data=json.load(open("Tools/animals_lowpoly.json"))
h,d=read(scene)
rid=lambda v:v["fileID"]
rr={rid(v["m_GameObject"]):v for k,_,_,v in d.values() if k==23}
done=set()
for k,_,_,m in d.values():
 if k!=33 or m["m_Mesh"]["guid"] not in paths:continue
 p=paths[m["m_Mesh"]["guid"]];name=p.stem
 if name in done:continue
 mh,md=read(p);mesh=md[4300000][3]
 pts=[];subs=[];mats=[]
 for mat,tris in data[name].items():
  start=len(pts)
  for t in tris:
   for v in t["v"]:pts.append((v,t["n"]))
  subs.append((start,len(pts)-start));mats.append(mat)
 total=len(pts);assert total<65536
 lo=[min(v[j] for v,n in pts) for j in range(3)];hi=[max(v[j] for v,n in pts) for j in range(3)]
 b=dict(m_Center=dict(zip("xyz",[(x+y)/2 for x,y in zip(lo,hi)])),m_Extent=dict(zip("xyz",[(y-x)/2 for x,y in zip(lo,hi)])))
 import copy
 mesh["m_SubMeshes"]=[dict(serializedVersion=2,firstByte=s*2,indexCount=c,topology=0,baseVertex=0,firstVertex=s,vertexCount=c,localAABB=copy.deepcopy(b)) for s,c in subs]
 mesh["m_LocalAABB"]=b
 raw=b"".join(struct.pack("<6f",*v,*n) for v,n in pts)
 mesh["m_VertexData"].update(m_VertexCount=total,m_DataSize=len(raw),_typelessdata="VP")
 mesh["m_IndexBuffer"]="IP"
 y=yaml.dump({"Mesh":mesh},Dumper=Compact,sort_keys=False,width=160)
 p.write_text(mh+"--- !u!43 &4300000\n"+y.replace("VP",raw.hex()).replace("IP",struct.pack("<"+"H"*total,*range(total)).hex()),encoding="utf-8")
 for k2,_,_,m2 in d.values():
  if k2==33 and m2["m_Mesh"]["guid"]==m["m_Mesh"]["guid"]:
   rr[rid(m2["m_GameObject"])]["m_Materials"]=[ref(x) for x in mats]
 done.add(name)
write(scene,h,d)
print("injected",len(done))
