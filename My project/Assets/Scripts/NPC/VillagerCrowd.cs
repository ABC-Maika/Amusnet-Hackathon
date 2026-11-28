using System.Collections.Generic;
using Amusnet.Mess;
using UnityEngine;
using UnityEngine.AI;

namespace Amusnet.NPC
{
    // Extra villagers who stroll the whole village. They are spawned at run time because VillagerAI needs the scorekeeper
    // (MessManager), which lives in the systems scene rather than in the map. Skipped when the map is played on its own.
    public sealed class VillagerCrowd : MonoBehaviour
    {
        [SerializeField] private GameObject[] prefabs;
        [SerializeField, Min(0)] private int count = 8;
        [SerializeField, Tooltip("Keep this far from the player's start so nobody spawns on top of the butterfly.")]
        private float clearRadius = 14f;

        // One frame late: path queries are not reliable on the very first frame of a freshly loaded map.
        private System.Collections.IEnumerator Start()
        {
            yield return null;
            yield return null;
            Spawn();
        }

        private void Spawn()
        {
            if (prefabs == null || prefabs.Length == 0 || !FindAnyObjectByType<MessManager>()) return;
            var spots = RoadSpots();
            var player = FindAnyObjectByType<ButterflyController>();
            // The NavMesh has cut-off islands: only start where the villager can reach the rest of the village.
            var centre = Terrain.activeTerrain ? Terrain.activeTerrain.terrainData.bounds.center + Terrain.activeTerrain.transform.position : transform.position;
            var anchor = centre;
            float best = float.MaxValue;
            foreach (var s in spots)
                if ((s - centre).sqrMagnitude < best && NavMesh.SamplePosition(s, out var near, 3f, NavMesh.AllAreas)) { best = (s - centre).sqrMagnitude; anchor = near.position; }
            if (spots.Count == 0 && NavMesh.SamplePosition(centre, out var mid, 40f, NavMesh.AllAreas)) anchor = mid.position;
            var path = new NavMeshPath();
            for (int placed = 0, tries = 0; placed < count && tries < count * 12; tries++)
            {
                var p = spots.Count > 0 ? spots[Random.Range(0, spots.Count)] : RandomTerrainPoint(centre);
                if (!NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas)) continue;
                if (player && (player.transform.position - hit.position).sqrMagnitude < clearRadius * clearRadius) continue;
                if (!NavMesh.CalculatePath(hit.position, anchor, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                var prefab = prefabs[placed % prefabs.Length];
                if (!prefab) continue;
                var go = Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.value * 360f, 0f), transform);
                go.name = prefab.name + " (crowd " + placed + ")";
                go.GetComponent<VillagerAI>().SetHome(hit.position);
                placed++;
            }
        }

        private static Vector3 RandomTerrainPoint(Vector3 centre)
        {
            var t = Terrain.activeTerrain;
            if (!t) return centre + Random.insideUnitSphere * 40f;
            var size = t.terrainData.size;
            var p = t.transform.position + new Vector3(Random.value * size.x, 0f, Random.value * size.z);
            p.y = t.SampleHeight(p) + t.transform.position.y;
            return p;
        }

        // Quad centres of the village's dirt roads, so the crowd starts on the lanes.
        private static List<Vector3> RoadSpots()
        {
            var list = new List<Vector3>();
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                if (mf.name != "Road" || !mf.sharedMesh || !mf.sharedMesh.isReadable) continue; // static batching makes the meshes unreadable in builds
                var v = mf.sharedMesh.vertices;
                for (int i = 0; i + 3 < v.Length; i += 4)
                    list.Add(mf.transform.TransformPoint((v[i] + v[i + 1] + v[i + 2] + v[i + 3]) * .25f));
            }
            return list;
        }
    }
}
