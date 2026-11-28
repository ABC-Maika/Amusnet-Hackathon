using Amusnet.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class OrchardCartSetup
{
    [InitializeOnLoadMethod]
    static void Queue() => EditorApplication.delayCall += Install;

    static void Install()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var scenario = Object.FindAnyObjectByType<OrchardChaseScenario>();
        if (!scenario || scenario.gameObject.scene.name != OrchardChaseScenario.SceneName) return;
        var data = new SerializedObject(scenario);
        if (data.FindProperty("hayCart").objectReferenceValue) return;
        var ladder = (Transform)data.FindProperty("ladderObject").objectReferenceValue;
        var direction = Vector3.ProjectOnPlane(ladder.up, Vector3.up).normalized;
        var across = Vector3.Cross(Vector3.up,direction);
        var site = ladder.position - direction * 3.05f;
        var terrain = Terrain.activeTerrain;
        if (terrain) site.y = terrain.SampleHeight(site) + terrain.transform.position.y;
        var cart = new GameObject("Orchard Hay Cart").transform;
        cart.SetParent(ladder.parent,false);
        cart.SetPositionAndRotation(site,Quaternion.LookRotation(across));
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Props/Wooden Cart/Wooden Cart.fbx"),cart);
        foreach (var part in model.GetComponentsInChildren<Transform>()) if (part.name.EndsWith("Crate")) part.gameObject.SetActive(false);
        model.transform.localScale = Vector3.one * .72f;
        model.transform.localPosition = new Vector3(0,0,.63f);
        var hayPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/Bound Hay.prefab");
        for (int i=0;i<2;i++)
        {
            var hay = (GameObject)PrefabUtility.InstantiatePrefab(hayPrefab,cart);
            hay.transform.localPosition = new Vector3(0,.87f,(i-.5f)*.68f);
            hay.transform.localScale = new Vector3(.67f,.58f,.58f);
            foreach(var collider in hay.GetComponentsInChildren<Collider>()) collider.enabled=false;
            var body=hay.GetComponent<Rigidbody>();
            if (body) body.isKinematic=true;
            foreach(var behaviour in hay.GetComponentsInChildren<MonoBehaviour>()) behaviour.enabled=false;
        }
        var landing = new GameObject("Hay Landing").transform;
        landing.SetParent(cart,false);
        landing.localPosition = new Vector3(0,1.50f,0);
        data.FindProperty("hayCart").objectReferenceValue=cart;
        data.FindProperty("hayLanding").objectReferenceValue=landing;
        var previousBird=(Transform)data.FindProperty("birdObject").objectReferenceValue;
        if(previousBird)previousBird.gameObject.SetActive(false);
        data.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scenario.gameObject.scene);
        EditorSceneManager.SaveScene(scenario.gameObject.scene);
        Selection.activeGameObject=cart.gameObject;
        SceneView.lastActiveSceneView?.Frame(new Bounds(site+Vector3.up*2,Vector3.one*11),false);
        System.IO.File.WriteAllText("../.orchard-cart-done.txt","Cart and landing saved.");
    }
}
