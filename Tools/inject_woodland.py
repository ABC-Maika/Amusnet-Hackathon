# Run from repo root after export_woodland.py: python -I Tools/inject_woodland.py
import json,re,uuid,subprocess,sys
from pathlib import Path
mats=Path("My project/Assets/Art/Forest Council/3D Materials")
scene=Path("My project/Assets/Scenes/Forest Council Intro.unity")
base=(mats/"Rabbit.mat").read_text(encoding="utf-8");meta=(mats/"Rabbit.mat.meta").read_text(encoding="utf-8")
combined={};pivots={}
for a in ("Rabbit","Squirrel","Hedgehog"):
    j=json.load(open(f"Tools/wa_{a}.json"));pivots[a]=j["pivots"]
    for mn,c in j["materials"].items():
        name=f"WA {a} {mn}";p=mats/(name+".mat")
        txt=base.replace("m_Name: Rabbit\n",f"m_Name: {name}\n")
        txt=re.sub(r"(_BaseColor|_Color): \{r: [^}]*\}",lambda m:f"{m.group(1)}: {{r: {c[0]:.4f}, g: {c[1]:.4f}, b: {c[2]:.4f}, a: 1}}",txt)
        p.write_text(txt,encoding="utf-8",newline="\n")
        if not p.with_name(p.name+".meta").exists():
            p.with_name(p.name+".meta").write_text(re.sub(r"guid: \w+","guid: "+uuid.uuid4().hex,meta),encoding="utf-8",newline="\n")
    for part,bym in j["parts"].items():
        combined[f"{a} {part}"]={f"WA {a} {mn}":t for mn,t in bym.items()}
json.dump(combined,open("Tools/animals_lowpoly.json","w"))
subprocess.check_call([sys.executable,"-I","Tools/inject_animals.py"])
# pivots in scene
t=scene.read_bytes().decode("utf-8").replace("\r\n","\n")
docs=re.split(r"(--- !u!\d+ &\d+\n)",t)
go={};tr={}
for i in range(1,len(docs),2):
    k=re.match(r"--- !u!(\d+) &(\d+)",docs[i]);kind,fid=k.group(1),int(k.group(2));b=docs[i+1]
    if kind=="1":go[fid]=re.search(r"m_Name: (.*)",b).group(1)
    if kind=="4":tr[fid]=(i+1,int(re.search(r"m_GameObject: \{fileID: (\d+)",b).group(1)),int(re.search(r"m_Father: \{fileID: (\d+)",b).group(1)))
def path(f):
    _,g,par=tr[f];return (path(par)+"/" if par in tr else "")+go[g]
want={"Head Turn Pivot":"Face","Speech Jaw Pivot":"Jaw","Left Ear Pivot":"Left Ear","Right Ear Pivot":"Right Ear","Gesture Paw Pivot":"Gesture Paw"}
for f,(idx,g,par) in tr.items():
    p=path(f).split("/")
    if len(p)<3 or p[-1] not in want:continue
    a={"Rabbit":"Rabbit","Red Squirrel":"Squirrel","Hedgehog":"Hedgehog"}.get(p[-4] if p[-1] in("Head Turn Pivot","Gesture Paw Pivot") else p[-4 if p[-1]=="Speech Jaw Pivot" or "Ear" in p[-1] else -4]) 
    # animal = path element after "Cast and Character Pivots"
    a={"Rabbit":"Rabbit","Red Squirrel":"Squirrel","Hedgehog":"Hedgehog"}.get(p[p.index("Cast and Character Pivots")+1]) if "Cast and Character Pivots" in p else None
    if not a:continue
    part=want[p[-1]];pv=pivots[a].get(part)
    if pv is None:continue
    if part!="Face" and part!="Gesture Paw":
        h=pivots[a]["Face"];pv=[pv[i]-h[i] for i in range(3)]
    if part=="Jaw":pass
    docs[idx]=re.sub(r"m_LocalPosition: \{[^}]*\}",f"m_LocalPosition: {{x: {pv[0]:.4f}, y: {pv[1]:.4f}, z: {pv[2]:.4f}}}",docs[idx],1)
    print("pivot",path(f).split("/",2)[-1],[round(x,3) for x in pv])
scene.write_bytes("".join(docs).encode("utf-8"))
