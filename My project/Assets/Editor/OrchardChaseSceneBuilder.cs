using System.Collections.Generic;
using Amusnet.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Creates "Village Orchard Chase": a copy of Village with OrchardChaseScenario attached and registered in Build Settings.
/// Menu: Tools/Orchard Chase/Build Scene. Batchmode: -executeMethod OrchardChaseSceneBuilder.Build
/// </summary>
public static class OrchardChaseSceneBuilder
{
    const string Source = "Assets/Scenes/Village.unity";
    const string Target = "Assets/Scenes/Variants/Village Orchard Chase.unity";

    [MenuItem("Tools/Orchard Chase/Build Scene")]
    public static void Build()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Target) == null)
        {
            if (!AssetDatabase.CopyAsset(Source, Target)) { Debug.LogError("[OrchardChase] Could not copy " + Source); return; }
            AssetDatabase.Refresh();
        }

        var scene = EditorSceneManager.OpenScene(Target, OpenSceneMode.Single);
        var existing = Object.FindFirstObjectByType<OrchardChaseScenario>();
        var go = existing ? existing.gameObject : new GameObject("Orchard Chase Scenario");
        var scenario = existing ? existing : go.AddComponent<OrchardChaseScenario>();

        var old = GameObject.Find("Orchard Chase Setup");
        if (old)
        {
            AddToBuildSettings();
            Debug.Log("[OrchardChase] The scene already has an editable orchard setup.");
            return;
        }
        var root = new GameObject("Orchard Chase Setup").transform;

        var orchard = GameObject.Find("7 Orchard");
        Vector3 centre = orchard ? Centre(orchard.transform) : Vector3.zero;
        Transform tree = orchard ? Nearest(orchard.transform, centre) : null;
        Vector3 treePos = tree ? tree.position : centre;
        Vector3 dir = new Vector3(1f, 0f, 0.35f).normalized;
        Vector3 basePos = Snap(treePos - dir * 2.2f);

        // Ladder: leans 14 degrees towards the tree.
        var ladder = new GameObject("Orchard Ladder").transform;
        ladder.SetParent(root);
        ladder.position = basePos;
        Vector3 axis = Vector3.Cross(Vector3.up, dir).normalized;
        ladder.rotation = Quaternion.AngleAxis(14f, axis);
        var wood = Mat("Orchard Wood", new Color(0.55f, 0.36f, 0.18f));
        for (int side = -1; side <= 1; side += 2)
            Part(ladder, PrimitiveType.Cube, "Rail", new Vector3(side * 0.32f, 2.4f, 0f), new Vector3(0.09f, 4.8f, 0.09f), wood);
        for (int i = 0; i < 9; i++)
            Part(ladder, PrimitiveType.Cube, "Rung", new Vector3(0f, 0.5f + i * 0.5f, 0f), new Vector3(0.64f, 0.07f, 0.07f), wood);
        Part(ladder, PrimitiveType.Cylinder, "Apple Basket", new Vector3(0.75f, 4.3f, 0f), new Vector3(0.7f, 0.2f, 0.7f),
            Mat("Orchard Basket", new Color(0.72f, 0.5f, 0.22f)));

        // Apple picker on the ladder.
        var picker = Place("Assets/Characters/Prefabs/Red Shirt.prefab", "Apple Picker", root);
        picker.SetParent(ladder, false);
        picker.localPosition = new Vector3(0f, 3.6f, 0.25f);
        picker.localRotation = Quaternion.identity;

        // Bird on a branch above the tree.
        var bird = Place("Assets/Prefabs/Flycatcher.prefab", "Orchard Bird", root);
        bird.position = treePos + Vector3.up * 6.2f;
        bird.rotation = Quaternion.LookRotation(-dir);
        bird.localScale *= 0.6f;

        // Helpers waiting by the orchard.
        string[] helperPaths = { "Assets/Characters/Prefabs/Honey.prefab", "Assets/Characters/Prefabs/Ribbon.prefab", "Assets/Characters/Prefabs/Mulberry.prefab" };
        var helpers = new Transform[helperPaths.Length];
        for (int i = 0; i < helpers.Length; i++)
        {
            helpers[i] = Place(helperPaths[i], "Orchard Helper " + (i + 1), root);
            helpers[i].position = Snap(basePos + new Vector3(-9f + i * 3f, 0f, -8f - i * 2f));
        }

        // Apple template (inactive, copied when the apples spill).
        var apple = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        apple.name = "Apple Template";
        Object.DestroyImmediate(apple.GetComponent<Collider>());
        apple.transform.SetParent(root);
        apple.transform.position = basePos;
        apple.transform.localScale = Vector3.one * 0.25f;
        apple.GetComponent<Renderer>().sharedMaterial = Mat("Orchard Apple", new Color(0.85f, 0.1f, 0.08f));
        apple.SetActive(false);

        var so = new SerializedObject(scenario);
        so.FindProperty("ladderObject").objectReferenceValue = ladder;
        so.FindProperty("villagerObject").objectReferenceValue = picker;
        so.FindProperty("birdObject").objectReferenceValue = bird;
        so.FindProperty("appleTemplate").objectReferenceValue = apple;
        var hp = so.FindProperty("helperObjects");
        hp.arraySize = helpers.Length;
        for (int i = 0; i < helpers.Length; i++) hp.GetArrayElementAtIndex(i).objectReferenceValue = helpers[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AddToBuildSettings();
        Debug.Log("[OrchardChase] Scene ready: " + Target);
    }

    static Transform Place(string path, string name, Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        GameObject go;
        if (prefab) go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        else { Debug.LogWarning("[OrchardChase] Missing prefab " + path); go = GameObject.CreatePrimitive(PrimitiveType.Capsule); }
        go.name = name;
        go.transform.SetParent(parent);
        return go.transform;
    }

    static void Part(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat)
    {
        var g = GameObject.CreatePrimitive(type);
        g.name = name;
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static Material Mat(string name, Color c)
    {
        const string dir = "Assets/Materials/OrchardChase";
        if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/Materials", "OrchardChase");
        string path = dir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", c);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Vector3 Centre(Transform root)
    {
        var sum = Vector3.zero; int n = 0;
        foreach (Transform c in root) { sum += c.position; n++; }
        return n > 0 ? sum / n : root.position;
    }

    static Transform Nearest(Transform root, Vector3 p)
    {
        Transform best = null; float d = float.MaxValue;
        foreach (Transform c in root)
        {
            if (!c.name.StartsWith("Tree")) continue;
            float s = (c.position - p).sqrMagnitude;
            if (s < d) { d = s; best = c; }
        }
        return best;
    }

    static Vector3 Snap(Vector3 p)
    {
        var t = Terrain.activeTerrain;
        if (t) p.y = t.SampleHeight(p) + t.transform.position.y;
        return p;
    }

    static void AddToBuildSettings()
    {
        var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        foreach (var s in list) if (s.path == Target) return;
        list.Add(new EditorBuildSettingsScene(Target, true));
        EditorBuildSettings.scenes = list.ToArray();
    }
}
