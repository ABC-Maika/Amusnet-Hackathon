using System;
using System.Collections;
using System.Reflection;
using System.IO;
using Amusnet.World;
using UnityEditor;
using UnityEngine;

internal static class OrchardSwoopCheck
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    [MenuItem("Tools/Orchard Chase/Check Swoop In Play Mode")]
    static void Setup()
    {
        if (!EditorApplication.isPlaying) return;
        var scenario=UnityEngine.Object.FindAnyObjectByType<OrchardChaseScenario>();
        if(scenario)scenario.StartCoroutine(Test(scenario));
    }

    static IEnumerator Test(OrchardChaseScenario scenario)
    {
        yield return null;
        const string path="../.orchard-swoop-check.txt";
        var type=scenario.GetType();
        object Read(string name)=>type.GetField(name,Flags).GetValue(scenario);
        void Set(string name,object value)=>type.GetField(name,Flags).SetValue(scenario,value);
        void Call(string name,params object[] args)=>type.GetMethod(name,Flags).Invoke(scenario,args);
        var probe=new GameObject("Orchard geometry check");
        try
        {
            var ladder=(Transform)Read("ladder");
            var hay=(Transform)Read("hayLanding");
            var lean=(Vector3)Read("ladderDir");
            if(!hay || Read("predator")==null)throw new Exception("Missing cart or predator");
            Vector3 side=Vector3.Cross(Vector3.up,lean);
            Vector3 rail=ladder.TransformPoint(new Vector3(0,1.5f,0));
            probe.transform.position=rail+side*1.2f-Vector3.up*.3f;
            if(scenario.TryClipLadder(probe.transform,rail+Vector3.up*2,rail-Vector3.up))
                throw new Exception("Vertical swoop incorrectly accepted");
            probe.transform.position=rail+side*1.2f-Vector3.up*.26f;
            if(!scenario.TryClipLadder(probe.transform,rail-side*2f,rail+side*.1f))
                throw new Exception("Side-on swoop did not register");
            if(((IList)Read("apples")).Count!=12)throw new Exception("Apples did not spill");
            for(int i=0;i<=96;i++){Set("phaseTime",i/60f);Call("UpdateLadderTips",1f/60f);}
            if(Read("phase").ToString()!="Fallen" || Vector3.Distance((Vector3)Read("fallSpot"),hay.position)>.01f)
                throw new Exception("Missed hay landing");
            Set("phaseTime",2f);Call("UpdateFallen",1f/60f);
            if(Read("phase").ToString()!="Chasing")throw new Exception("No chase after climbing down");
            File.WriteAllText(path,"PASS: steep swoop missed, side-on swoop clipped, 12 apples spilled, picker landed on hay and entered chase.");
        }
        catch(Exception e) { File.WriteAllText(path,e.ToString()); }
        finally { UnityEngine.Object.Destroy(probe); }
    }
}
