using System.Collections;
using System.Collections.Generic;
using Amusnet.Mess;
using UnityEngine;

namespace Amusnet.World
{
    /// <summary>
    /// When the apple picker lands, the earth shakes and a crack tears across the village to the
    /// fountain. The fountain splits and a geyser erupts from the gap.
    /// Started with OrchardCatastrophe.Run(fallPoint).
    /// </summary>
    public sealed class OrchardCatastrophe : MonoBehaviour
    {
        public static bool Started { get; private set; }
        static OrchardCatastrophe active;

        const float CrackTime = 4.5f;

        Vector3 from, to;
        Transform fountain;
        ButterflyCamera cam;
        Texture2D dot;
        readonly List<Object> generatedAssets = new();
        Vector3 crackDirection;
        Transform basin;
        Fissure mainFissure;

        T Own<T>(T asset) where T : Object
        {
            generatedAssets.Add(asset);
            return asset;
        }

        public static void Run(Vector3 fallPoint)
        {
            if (Started) return;
            Started = true;
            new GameObject("Orchard Catastrophe").AddComponent<OrchardCatastrophe>().Begin(fallPoint);
        }

        void OnEnable() => MeteorStrike.Impacted += OnMeteorImpact;
        void OnDisable() => MeteorStrike.Impacted -= OnMeteorImpact;

        // The meteor buries the spring: the geyser stops instead of spraying on through the mushroom cloud.
        void OnMeteorImpact(Vector3 at, float radius)
        {
            StopAllCoroutines();
            foreach (var ps in GetComponentsInChildren<ParticleSystem>()) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void OnDestroy()
        {
            if (active == this) active = null;
            Started = false;
            foreach (var asset in generatedAssets)
                if (asset) Destroy(asset);
        }

        void Begin(Vector3 fallPoint)
        {
            active = this;
            var go = GameObject.Find("Village Fountain") ?? GameObject.Find("Fountain");
            fountain = go ? go.transform : null;
            from = fallPoint;
            basin = fountain ? fountain.Find("Basin") : null;
            var stone = fountain ? fountain.Find("Stone") : null;
            to = basin ? basin.position : stone && stone.TryGetComponent<Renderer>(out var stoneRenderer)
                ? new Vector3(stoneRenderer.bounds.center.x, fountain.position.y, stoneRenderer.bounds.center.z)
                : fountain ? fountain.position : fallPoint + Vector3.right * 40f;
            crackDirection = Vector3.ProjectOnPlane(to - from, Vector3.up).normalized;
            if (crackDirection == Vector3.zero) crackDirection = Vector3.right;
            cam = FindAnyObjectByType<ButterflyCamera>();
            dot = Own(MakeDot());
            StartCoroutine(Sequence());
        }

        internal static bool TryFindCraterDrop(Vector3 start, Vector3 end, out Vector3 entry)
        {
            entry = default;
            return active && active.mainFissure != null && active.mainFissure.TryFindDrop(start, end, out entry);
        }

        IEnumerator Sequence()
        {
            LaunchAboveOrchard();
            HudNotice.Show("The ground cracks open!");
            if (cam) cam.Shake(0.36f);
            StartCoroutine(ShakeFountain(CrackTime + 0.5f));
            yield return new WaitForSeconds(0.55f);
            yield return Crack();

            HudNotice.Show("The fountain splits!");
            if (cam) cam.Shake(0.28f);
            yield return SplitFountain();

            HudNotice.Show("A geyser! Fly through the jet to launch upward.");
            if (cam) cam.Shake(0.22f);
            yield return Geyser();
        }

        void LaunchAboveOrchard()
        {
            var butterfly = Butterfly.Death.ButterflyLocator.Find();
            if (!butterfly || !butterfly.TryGetComponent<ButterflyController>(out var player) ||
                !player.isActiveAndEnabled || !butterfly.TryGetComponent<CharacterController>(out var motor) ||
                !motor.enabled) return;

            Vector3 start = butterfly.position;
            Physics.SyncTransforms();
            if (!HasLaunchClearance(start, motor))
            {
                Vector3 best = start;
                float bestDistance = float.PositiveInfinity;
                for (int ring = 1; ring <= 3 && float.IsPositiveInfinity(bestDistance); ring++)
                for (int i = 0; i < 12; i++)
                {
                    Vector3 direction = Quaternion.AngleAxis(i * 30f, Vector3.up) * crackDirection;
                    Vector3 candidate = start + direction * (ring * 2f);
                    candidate.y = Mathf.Max(start.y, GroundY(candidate) + 1f);
                    float distance = (candidate - start).sqrMagnitude;
                    if (distance >= bestDistance || !HasLaunchClearance(candidate, motor)) continue;
                    best = candidate;
                    bestDistance = distance;
                }
                if (best != start)
                {
                    motor.enabled = false;
                    butterfly.position = best;
                    motor.enabled = true;
                }
            }
            player.LaunchUpward(25f);
        }

        static bool HasLaunchClearance(Vector3 position, CharacterController motor)
        {
            Vector3 scale = motor.transform.lossyScale;
            float radius = Mathf.Max(0.15f, motor.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));
            float axis = Mathf.Max(0f, motor.height * Mathf.Abs(scale.y) * 0.5f - radius);
            Vector3 center = position + motor.transform.TransformVector(motor.center);
            Vector3 top = center + Vector3.up * axis, bottom = center - Vector3.up * axis;
            foreach (var hit in Physics.OverlapCapsule(bottom, top, radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(motor.transform)) return false;
            foreach (var hit in Physics.CapsuleCastAll(bottom, top, radius, Vector3.up, 12f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(motor.transform)) return false;
            return true;
        }

        // ---------- crack in the ground ----------

        IEnumerator ShakeFountain(float duration)
        {
            if (!fountain) yield break;
            Vector3 rest = fountain.localPosition;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float amp = 0.075f * Mathf.Sin(Mathf.PI * t / duration);
                fountain.localPosition = rest + new Vector3(Mathf.Sin(t * 37f), Mathf.Sin(t * 44f) * 0.35f,
                    Mathf.Cos(t * 29f)) * amp;
                yield return null;
            }
            fountain.localPosition = rest;
        }

        IEnumerator Crack()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var materials = new[]
            {
                Own(new Material(lit) { color = new Color(.22f, .16f, .105f) }),
                Own(new Material(lit) { color = new Color(.125f, .091f, .071f) }),
                Own(new Material(unlit) { color = new Color(.027f, .039f, .065f) })
            };

            var random = new System.Random(281);
            var main = mainFissure = CreateFissure("Ground fissure", from, to, 1f, materials, random);
            var forks = new Fissure[5];
            var forkStarts = new float[forks.Length];
            var side = Vector3.Cross(Vector3.up, crackDirection);
            for (int i = 0; i < forks.Length; i++)
            {
                float start = 0.19f + i * 0.145f;
                forkStarts[i] = start;
                Vector3 branch = main.Nodes[Mathf.RoundToInt(start * (main.Nodes.Length - 1))];
                float length = 2.3f + (float)random.NextDouble() * 3f;
                Vector3 tip = branch + crackDirection * (length * 0.6f) + side * (length * (i % 2 == 0 ? 1f : -1f));
                forks[i] = CreateFissure("Side fracture", branch, tip, 0.34f, materials, random);
            }

            var dust = Dust(from);
            dust.transform.position = new Vector3(from.x, GroundY(from) + .18f, from.z);
            dust.Emit(35);
            float elapsed = 0f;
            while (true)
            {
                float time = Mathf.Clamp01(elapsed / CrackTime);
                float progress = Mathf.SmoothStep(0f, 1f, time);
                Vector3 front = main.Draw(progress);
                front.y = GroundY(front) + 0.18f;
                dust.transform.position = front;
                for (int i = 0; i < forks.Length; i++)
                    if (progress >= forkStarts[i])
                        forks[i].Draw(Mathf.Clamp01((progress - forkStarts[i]) / 0.16f));
                if (time >= 1f) break;
                elapsed += Time.deltaTime;
                yield return null;
            }
            dust.Stop();
            Destroy(dust.gameObject, 4f);
        }

        Fissure CreateFissure(string name, Vector3 start, Vector3 end, float scale, Material[] materials, System.Random random)
        {
            Vector3 along = Vector3.ProjectOnPlane(end - start, Vector3.up);
            Vector3 side = Vector3.Cross(Vector3.up, along.normalized);
            int segments = Mathf.Clamp(Mathf.CeilToInt(along.magnitude / .42f), 6, 500);
            var nodes = new Vector3[segments + 1];
            var widths = new float[nodes.Length];
            var jaggedEdge = new float[nodes.Length];
            float offset = 0f, target = 0f;
            for (int i = 0; i <= segments; i++)
            {
                if (i % 4 == 0) target = ((float)random.NextDouble() * 2f - 1f) * .62f;
                offset = Mathf.MoveTowards(offset, target, .35f);
                float t = i / (float)segments;
                nodes[i] = Vector3.Lerp(start, end, t) + side * (offset * Mathf.Sin(t * Mathf.PI) * scale);
                widths[i] = Mathf.Lerp(.57f, 1.33f, (float)random.NextDouble());
                jaggedEdge[i] = (float)random.NextDouble();
            }
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var mesh = Own(new Mesh { name = name });
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return new Fissure(mesh, nodes, widths, jaggedEdge, side, scale);
        }

        sealed class Fissure
        {
            public readonly Vector3[] Nodes;
            readonly Mesh mesh;
            readonly float[] widths, edge;
            readonly Vector3 side;
            readonly float scale;
            readonly List<Vector3> vertices = new();
            readonly List<int> rocks = new(), faces = new(), opening = new();
            readonly List<int> dropTriangles = new();
            bool finished;

            public Fissure(Mesh mesh, Vector3[] nodes, float[] widths, float[] edge, Vector3 side, float scale)
            {
                this.mesh = mesh;
                Nodes = nodes;
                this.widths = widths;
                this.edge = edge;
                this.side = side;
                this.scale = scale;
            }

            public Vector3 Draw(float progress)
            {
                if (finished) return Nodes[Nodes.Length - 1];
                vertices.Clear();
                rocks.Clear();
                faces.Clear();
                opening.Clear();
                dropTriangles.Clear();
                float tip = progress * (Nodes.Length - 1);
                int rows = Mathf.Clamp(Mathf.CeilToInt(tip), 1, Nodes.Length - 1);
                Vector3 last = Nodes[0];
                for (int i = 0; i <= rows; i++)
                {
                    bool isTip = i == rows;
                    Vector3 point = isTip ? Vector3.Lerp(Nodes[i - 1], Nodes[i], tip - (i - 1)) : Nodes[i];
                    float age = Mathf.Clamp01((tip - i) / 4f);
                    float taper = scale < 1f ? Mathf.Lerp(1f, .08f, i / (float)(Nodes.Length - 1)) : 1f;
                    float width = Mathf.Lerp(.012f, .48f * widths[i] * scale * taper, age);
                    // The first rupture opens wider near the picker. The rest tapers back into a fissure.
                    if (scale == 1f)
                    {
                        float distance = Vector3.Distance(point, Nodes[0]);
                        width += 1.2f * age * Mathf.SmoothStep(1f, 0f, distance / 8f);
                    }
                    float ridge = Mathf.Lerp(.055f, .24f, edge[i]) * age * scale;
                    AddVertex(point, -width * (1.02f + .45f * edge[i]), .015f);
                    AddVertex(point, -width * .64f, .065f + ridge);
                    AddVertex(point, -width * .38f, .026f);
                    AddVertex(point, width * .42f, .026f);
                    AddVertex(point, width * .66f, .065f + ridge * .83f);
                    AddVertex(point, width * (1.03f + (1f - edge[i]) * .45f), .015f);
                    last = point;
                }

                for (int i = 0; i < rows; i++)
                {
                    int j = i * 6;
                    Strip(rocks, j);
                    Strip(faces, j + 1);
                    Strip(opening, j + 2);
                    if (HasRoomToDrop(j + 2) && HasRoomToDrop(j + 8))
                        Strip(dropTriangles, j + 2);
                    Strip(faces, j + 3);
                    Strip(rocks, j + 4);
                }
                mesh.Clear();
                mesh.SetVertices(vertices);
                mesh.subMeshCount = 3;
                mesh.SetTriangles(rocks, 0);
                mesh.SetTriangles(faces, 1);
                mesh.SetTriangles(opening, 2);
                mesh.RecalculateNormals();
                finished = progress >= 1f;
                return last;
            }

            public bool TryFindDrop(Vector3 start, Vector3 end, out Vector3 entry)
            {
                // Sample the movement sweep against the same triangles as the visible opening.
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(start, end) / .12f));
                for (int step = 0; step <= steps; step++)
                {
                    Vector3 point = Vector3.Lerp(start, end, step / (float)steps);
                    for (int i = 0; i < dropTriangles.Count; i += 3)
                    {
                        Vector3 a = vertices[dropTriangles[i]];
                        Vector3 b = vertices[dropTriangles[i + 1]];
                        Vector3 c = vertices[dropTriangles[i + 2]];
                        if (Side(a, b, point) < 0f || Side(b, c, point) < 0f || Side(c, a, point) < 0f)
                            continue;
                        entry = new Vector3(point.x, GroundY(point), point.z);
                        return true;
                    }
                }
                entry = default;
                return false;
            }

            static float Side(Vector3 a, Vector3 b, Vector3 point)
            {
                return (b.z - a.z) * (point.x - a.x) - (b.x - a.x) * (point.z - a.z);
            }

            bool HasRoomToDrop(int index)
            {
                Vector3 gap = vertices[index + 1] - vertices[index];
                return gap.x * gap.x + gap.z * gap.z > .6f * .6f;
            }

            void AddVertex(Vector3 point, float offset, float lift)
            {
                Vector3 position = point + side * offset;
                // Keep the mouth visible where the fissure crosses the raised road mesh.
                position.y = GroundY(position) + 0.08f + lift;
                vertices.Add(position);
            }

            static void Strip(List<int> indices, int start)
            {
                indices.Add(start); indices.Add(start + 6); indices.Add(start + 1);
                indices.Add(start + 1); indices.Add(start + 6); indices.Add(start + 7);
            }
        }

        // ---------- fountain split ----------

        static readonly string[] PartNames = { "Basin", "Pillar", "Top bowl", "Water" };

        IEnumerator SplitFountain()
        {
            if (!fountain) yield break;
            Vector3 dir = crackDirection;

            var halves = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                halves[i] = new GameObject("Fountain Half " + (i + 1)).transform;
                halves[i].SetParent(transform, false);
                halves[i].position = to;
                // Local +X runs along the crack, local +Z is the side this half slides to.
                halves[i].rotation = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up) * (i == 0 ? 1f : -1f) * -1f, Vector3.up);
                // LookRotation(forward = +Z). Make +X match the crack for half 0, flipped for half 1.
            }
            var stone = fountain.Find("Stone");
            if (stone && stone.TryGetComponent<MeshFilter>(out var stoneFilter) &&
                stone.TryGetComponent<MeshRenderer>(out var stoneRenderer) &&
                stoneFilter.sharedMesh && stoneFilter.sharedMesh.isReadable)
            {
                // The Village prefab uses one continuous stone mesh. Slice its actual geometry and stop its water FX.
                for (int i = 0; i < halves.Length; i++)
                {
                    Transform half = halves[i];
                    var mesh = Own(SliceStone(stoneFilter, half));
                    half.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    half.gameObject.AddComponent<MeshRenderer>().sharedMaterials = stoneRenderer.sharedMaterials;
                }
                fountain.gameObject.SetActive(false);
            }

            // The older orchard setup uses separate primitive pieces.
            foreach (var part in fountain.GetComponentsInChildren<Transform>(true))
            {
                if (!fountain.gameObject.activeSelf) break;
                if (System.Array.IndexOf(PartNames, part.name) < 0) continue;
                var mr = part.GetComponent<MeshRenderer>();
                if (!mr) continue;
                float radius = part.lossyScale.x * 0.5f;
                float height = Mathf.Abs(part.lossyScale.y) * 2f;
                for (int i = 0; i < 2; i++)
                {
                    var h = new GameObject(part.name + " Half");
                    h.transform.SetParent(halves[i], false);
                    h.transform.position = part.position;
                    h.transform.rotation = halves[i].rotation;
                    h.AddComponent<MeshFilter>().sharedMesh = Own(HalfCylinder(radius, height));
                    h.AddComponent<MeshRenderer>().sharedMaterial = mr.sharedMaterial;
                }
                part.gameObject.SetActive(false);
            }

            if (halves[0].childCount == 0 && !halves[0].GetComponent<MeshFilter>())
            {
                // The fountain prefab has no named basin parts to halve: it sinks into the opening ground instead.
                Vector3 rest = fountain.position;
                for (float t = 0f; t < 3f; t += Time.deltaTime)
                {
                    fountain.position = rest + Vector3.down * (1.2f * Mathf.SmoothStep(0f, 1f, t / 3f));
                    yield return null;
                }
                yield break;
            }

            Vector3[] start = { halves[0].position, halves[1].position };
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                float f = Mathf.SmoothStep(0f, 1f, t / 3f);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 away = halves[i].forward;
                    halves[i].position = start[i] + away * (1.6f * f) + Vector3.down * (0.18f * f);
                    // Tilt away from the gap around the crack axis.
                    halves[i].rotation = Quaternion.AngleAxis(14f * f, Vector3.Cross(Vector3.up, away).normalized) *
                        Quaternion.LookRotation(away, Vector3.up);
                    halves[i].position += new Vector3(Mathf.Sin(t * 60f), 0f, Mathf.Cos(t * 47f)) * 0.03f * (1f - f);
                }
                yield return null;
            }
            for (int i = 0; i < halves.Length; i++)
            {
                Vector3 away = Vector3.Cross(Vector3.up, dir) * (i == 0 ? 1f : -1f);
                halves[i].SetPositionAndRotation(start[i] + away * 1.6f + Vector3.down * .18f,
                    Quaternion.AngleAxis(14f, Vector3.Cross(Vector3.up, away)) * Quaternion.LookRotation(away));
                if (halves[i].TryGetComponent<MeshFilter>(out var halfFilter))
                    halves[i].gameObject.AddComponent<MeshCollider>().sharedMesh = halfFilter.sharedMesh;
            }
        }

        readonly struct CutVertex
        {
            public readonly Vector3 position, normal;
            public readonly Vector2 uv;
            public CutVertex(Vector3 position, Vector3 normal, Vector2 uv)
            {
                this.position = position;
                this.normal = normal;
                this.uv = uv;
            }
        }

        static Mesh SliceStone(MeshFilter source, Transform half)
        {
            var original = source.sharedMesh;
            var positions = original.vertices;
            var normals = original.normals;
            var uvs = original.uv;
            Matrix4x4 toHalf = half.worldToLocalMatrix * source.transform.localToWorldMatrix;
            Matrix4x4 normalMatrix = toHalf.inverse.transpose;
            var sourceVertices = new CutVertex[positions.Length];
            for (int i = 0; i < positions.Length; i++)
                sourceVertices[i] = new CutVertex(toHalf.MultiplyPoint3x4(positions[i]),
                    normals.Length == positions.Length ? normalMatrix.MultiplyVector(normals[i]).normalized : Vector3.up,
                    uvs.Length == positions.Length ? uvs[i] : Vector2.zero);

            var clipped = new List<CutVertex>(4);
            var vertices = new List<Vector3>();
            var resultNormals = new List<Vector3>();
            var resultUvs = new List<Vector2>();
            var cuts = new List<(Vector3 low, Vector3 high)>();
            var triangles = new List<int>[original.subMeshCount];
            for (int submesh = 0; submesh < triangles.Length; submesh++)
            {
                var indices = original.GetTriangles(submesh);
                var output = triangles[submesh] = new List<int>();
                for (int face = 0; face < indices.Length; face += 3)
                {
                    clipped.Clear();
                    Vector3 firstCut = default;
                    int crossings = 0;
                    CutVertex previous = sourceVertices[indices[face + 2]];
                    for (int edge = 0; edge < 3; edge++)
                    {
                        CutVertex current = sourceVertices[indices[face + edge]];
                        if ((previous.position.z < 0f) != (current.position.z < 0f))
                        {
                            float t = previous.position.z / (previous.position.z - current.position.z);
                            Vector3 point = Vector3.Lerp(previous.position, current.position, t);
                            point.z = 0f;
                            clipped.Add(new CutVertex(point,
                                Vector3.Lerp(previous.normal, current.normal, t).normalized, Vector2.Lerp(previous.uv, current.uv, t)));
                            if (crossings++ == 0) firstCut = point;
                            else if (Mathf.Abs(firstCut.y - point.y) > .0001f)
                                cuts.Add(firstCut.y < point.y ? (firstCut, point) : (point, firstCut));
                        }
                        if (current.position.z >= 0f) clipped.Add(current);
                        previous = current;
                    }
                    if (clipped.Count < 3) continue;
                    int first = vertices.Count;
                    foreach (CutVertex vertex in clipped)
                    {
                        vertices.Add(vertex.position);
                        resultNormals.Add(vertex.normal);
                        resultUvs.Add(vertex.uv);
                    }
                    for (int corner = 1; corner < clipped.Count - 1; corner++)
                    {
                        output.Add(first);
                        output.Add(first + corner);
                        output.Add(first + corner + 1);
                    }
                }
            }
            AddStoneCutFace(cuts, vertices, resultNormals, resultUvs, triangles[0]);
            var mesh = new Mesh { name = "Split fountain stone", subMeshCount = triangles.Length,
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(resultNormals);
            mesh.SetUVs(0, resultUvs);
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i);
            return mesh;
        }

        static void AddStoneCutFace(List<(Vector3 low, Vector3 high)> cuts, List<Vector3> vertices,
            List<Vector3> normals, List<Vector2> uv, List<int> triangles)
        {
            // Fill pairs of crossings per band so the basin's open bowl stays hollow.
            var levels = new List<float>(cuts.Count * 2);
            foreach (var (low, high) in cuts) { levels.Add(low.y); levels.Add(high.y); }
            levels.Sort();
            var spans = new List<(float left, float right)>();
            for (int i = 1; i < levels.Count; i++)
            {
                float bottom = levels[i - 1], top = levels[i];
                if (top - bottom < .0001f) continue;
                float middle = (bottom + top) * .5f;
                spans.Clear();
                foreach (var (low, high) in cuts)
                    if (middle > low.y && middle < high.y)
                        spans.Add((Mathf.Lerp(low.x, high.x, Mathf.InverseLerp(low.y, high.y, bottom)),
                            Mathf.Lerp(low.x, high.x, Mathf.InverseLerp(low.y, high.y, top))));
                spans.Sort((a, b) => (a.left + a.right).CompareTo(b.left + b.right));
                for (int pair = 1; pair < spans.Count; pair += 2)
                {
                    var a = spans[pair - 1];
                    var b = spans[pair];
                    if (Mathf.Abs(a.left + a.right - b.left - b.right) < .0001f) continue;
                    int first = vertices.Count;
                    vertices.Add(new Vector3(a.left, bottom, 0f));
                    vertices.Add(new Vector3(b.left, bottom, 0f));
                    vertices.Add(new Vector3(b.right, top, 0f));
                    vertices.Add(new Vector3(a.right, top, 0f));
                    for (int n = first; n < first + 4; n++)
                    {
                        normals.Add(Vector3.back);
                        uv.Add(new Vector2(vertices[n].x, vertices[n].y));
                    }
                    triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
                    triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
                }
            }
        }

        // Half cylinder lying along +Z (cut face is the plane z = 0, the solid is z >= 0), centred vertically.
        static Mesh HalfCylinder(float r, float h)
        {
            const int seg = 20;
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float y0 = -h * 0.5f, y1 = h * 0.5f;

            // Curved wall.
            for (int i = 0; i <= seg; i++)
            {
                float a = Mathf.PI * i / seg;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * r + Vector3.up * y0); nrm.Add(d); uv.Add(new Vector2(i / (float)seg, 0f));
                v.Add(d * r + Vector3.up * y1); nrm.Add(d); uv.Add(new Vector2(i / (float)seg, 1f));
            }
            for (int i = 0; i < seg; i++)
            {
                int k = i * 2;
                tri.AddRange(new[] { k, k + 1, k + 2, k + 1, k + 3, k + 2 });
            }
            // Caps.
            AddCap(v, nrm, uv, tri, r, y1, seg, true);
            AddCap(v, nrm, uv, tri, r, y0, seg, false);
            // Flat cut face.
            int b = v.Count;
            v.Add(new Vector3(-r, y0, 0f)); v.Add(new Vector3(r, y0, 0f)); v.Add(new Vector3(r, y1, 0f)); v.Add(new Vector3(-r, y1, 0f));
            for (int i = 0; i < 4; i++) { nrm.Add(Vector3.back); }
            uv.Add(Vector2.zero); uv.Add(Vector2.right); uv.Add(Vector2.one); uv.Add(Vector2.up);
            tri.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });

            var m = new Mesh { name = "Half Cylinder" };
            m.SetVertices(v); m.SetNormals(nrm); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        static void AddCap(List<Vector3> v, List<Vector3> nrm, List<Vector2> uv, List<int> tri, float r, float y, int seg, bool up)
        {
            int c = v.Count;
            v.Add(new Vector3(0f, y, 0f)); nrm.Add(up ? Vector3.up : Vector3.down); uv.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= seg; i++)
            {
                float a = Mathf.PI * i / seg;
                v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                nrm.Add(up ? Vector3.up : Vector3.down);
                uv.Add(new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f));
            }
            for (int i = 0; i < seg; i++)
            {
                if (up) tri.AddRange(new[] { c, c + i + 2, c + i + 1 });
                else tri.AddRange(new[] { c, c + i + 1, c + i + 2 });
            }
        }

        // ---------- the spring ----------

        IEnumerator Geyser()
        {
            var go = new GameObject("Spring Eruption");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(to.x, GroundY(to) + 0.3f, to.z);
            go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.6f, 3.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(20f, 30f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.48f, 1.15f);
            main.gravityModifier = 1.1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 2500;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.55f, 0.8f, 1f, 0.75f), new Color(0.9f, 0.97f, 1f, 0.85f));
            var em = ps.emission; em.rateOverTime = 0f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 7f; sh.radius = 0.9f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 1.6f)));
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = Own(new Material(Shader.Find("Sprites/Default")) { mainTexture = dot });
            rend.sortingFudge = 2f;
            ps.Play();
            ps.Emit(65);
            var foam = Dust(go.transform.position);
            var spray = foam.main;
            spray.startColor = new Color(.70f, .90f, 1f, .5f);
            spray.startSize = new ParticleSystem.MinMaxCurve(.6f, 1.55f);
            var foamEmission = foam.emission;
            foamEmission.rateOverTime = 95f;

            // The initial eruption settles into a steady jet the player can use again.
            const float jetRadius = 1.15f;
            const float jetHeight = 15f;
            ButterflyController player = null;
            Vector3 previous = default;
            bool wasInside = false;
            float time = 0f;
            float nextLaunch = 0f;
            while (true)
            {
                if (GameFlow.Instance != null && !GameFlow.Instance.IsRunning)
                {
                    if (player) previous = player.transform.position;
                    yield return null;
                    continue;
                }
                time += Time.deltaTime;
                float pressure = Mathf.SmoothStep(0.35f, 1f, time / 0.8f) *
                    Mathf.Lerp(420f, 170f, Mathf.SmoothStep(0f, 1f, (time - 3f) / 5f));
                em.rateOverTime = pressure;
                foamEmission.rateOverTime = Mathf.Lerp(95f, 40f, Mathf.Clamp01((time - 3f) / 5f));

                if (!player)
                {
                    var target = Butterfly.Death.ButterflyLocator.Find();
                    if (target) player = target.GetComponent<ButterflyController>();
                    if (player) previous = player.transform.position;
                    wasInside = false;
                }
                if (player && player.isActiveAndEnabled)
                {
                    Vector3 position = player.transform.position;
                    Vector3 origin = go.transform.position;
                    bool inside = CrossesJet(position - origin, position - origin, jetRadius, jetHeight);
                    if (!wasInside && time >= nextLaunch &&
                        CrossesJet(previous - origin, position - origin, jetRadius, jetHeight))
                    {
                        player.LaunchUpward(24f);
                        if (cam) cam.Shake(0.22f);
                        nextLaunch = time + 0.85f;
                    }
                    wasInside = inside;
                    previous = position;
                }
                else if (player)
                {
                    previous = player.transform.position;
                    wasInside = false;
                }
                yield return null;
            }
        }

        // Sweep against the finite column so a fast horizontal pass cannot skip over the lift zone.
        static bool CrossesJet(Vector3 from, Vector3 to, float radius, float height)
        {
            Vector3 step = to - from;
            float first = 0f, last = 1f;
            if (Mathf.Abs(step.y) < 0.0001f)
            {
                if (from.y < -0.35f || from.y > height) return false;
            }
            else
            {
                float a = (-0.35f - from.y) / step.y;
                float b = (height - from.y) / step.y;
                first = Mathf.Max(0f, Mathf.Min(a, b));
                last = Mathf.Min(1f, Mathf.Max(a, b));
                if (first > last) return false;
            }

            Vector2 horizontal = new Vector2(step.x, step.z);
            Vector2 start = new Vector2(from.x, from.z);
            float t = horizontal.sqrMagnitude < 0.0001f ? first :
                Mathf.Clamp(-Vector2.Dot(start, horizontal) / horizontal.sqrMagnitude, first, last);
            return (start + horizontal * t).sqrMagnitude <= radius * radius;
        }

        // ---------- helpers ----------

        ParticleSystem Dust(Vector3 at)
        {
            var go = new GameObject("Crack Dust");
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = 0.8f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.1f);
            main.gravityModifier = -0.05f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = new Color(0.65f, 0.62f, 0.56f, 0.48f);
            var em = ps.emission; em.rateOverTime = 60f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Hemisphere; sh.radius = 1f;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = Own(new Material(Shader.Find("Sprites/Default")) { mainTexture = dot });
            ps.Play();
            return ps;
        }

        static float GroundY(Vector3 p)
        {
            var t = Terrain.activeTerrain;
            if (t) return t.SampleHeight(p) + t.transform.position.y;
            return Physics.Raycast(p + Vector3.up * 100f, Vector3.down, out var hit, 300f) ? hit.point.y : p.y;
        }

        static Texture2D MakeDot()
        {
            const int s = 32;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(s / 2f - 0.5f, s / 2f - 0.5f)) / (s / 2f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(1f - d) * Mathf.Clamp01(1f - d) * 1.4f));
                }
            tex.Apply();
            return tex;
        }
    }
}
