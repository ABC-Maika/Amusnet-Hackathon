using Amusnet.Audio;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace Amusnet.Mess
{
    // A horse pulls a cart loaded with TNT around the village, pausing at stops. The butterfly dusts the fuse with pollen
    // (hold Space close to the cart); the horse bolts, the fuse burns down and the blast wrecks whatever stands nearby:
    // houses, trees, even bridges. Wherever the cart is stopped decides what goes up.
    public sealed class TntCart : MonoBehaviour
    {
        private enum State { Roam, Lit, Gone }

        [SerializeField] private Vector3[] route;      // the road the cart follows (ping-pong), baked from the village roads
        [SerializeField] private Vector3[] stopPoints; // places it pauses at: the bridge centres
        [SerializeField] private Transform horse;
        [SerializeField] private Transform[] hideOnBoom;
        [SerializeField] private Vector3 fuseLocal = new Vector3(0f, 2.3f, 0.6f);
        [SerializeField] private float speed = 4f;
        [SerializeField] private float acceleration = 2.5f;
        [SerializeField] private float dwell = 6f;
        [SerializeField] private float igniteRange = 7f;
        [SerializeField] private float chargeTime = 1.1f;
        [SerializeField] private float fuseTime = 4.5f;
        [SerializeField] private float blastRadius = 13f;
        [SerializeField] private float blastPower = 14f;
        [SerializeField] private float respawnDelay = 20f;
        [SerializeField] private float wheelRadius = 0.34f;
        [SerializeField, Tooltip("Half the width the cart needs. Route stretches that clip scenery are pushed clear of it.")] private float clearance = 1.5f;

        private State state;
        /// <summary>True while the cart is out on the road (not lit and not blown up).</summary>
        public bool IsRoaming => state == State.Roam;
        private Transform player;
        private Animator horseAnim;
        private Rigidbody rb;
        private Collider[] colliders;
        private Vector3 horseLocalPos;
        private Quaternion horseLocalRot;
        private float[] cum, stopS;
        private int dir = 1, lastStop = -1;
        private float s, cur, yaw, dwellT, charge, fuse, goneT, slowT, horseRun, sway, nextHooves;
        private Vector3 pos;
        private Transform[] wheels, crates;
        private Quaternion[] crateRot;
        private GameObject sparks;
        private Material cartMat;

        private void Start()
        {
            var c = FindAnyObjectByType<ButterflyController>();
            if (c) player = c.transform;
            if (horse)
            {
                horseAnim = horse.GetComponentInChildren<Animator>();
                horseLocalPos = horse.localPosition;
                horseLocalRot = horse.localRotation;
            }
            foreach (var h in hideOnBoom)
                if (h && !cartMat) { var r = h.GetComponentInChildren<Renderer>(); if (r) cartMat = r.sharedMaterial; }

            rb = GetComponent<Rigidbody>();
            colliders = GetComponentsInChildren<Collider>();
            var wl = new System.Collections.Generic.List<Transform>();
            var cl = new System.Collections.Generic.List<Transform>();
            foreach (var t in GetComponentsInChildren<Transform>())
            {
                if (t.name.Contains("Wheel")) wl.Add(t);
                else if (t.name.EndsWith("Crate") && t.parent == transform) cl.Add(t);
            }
            wheels = wl.ToArray();
            crates = cl.ToArray();
            crateRot = new Quaternion[crates.Length];
            for (int i = 0; i < crates.Length; i++) crateRot[i] = crates[i].localRotation;

            RepairRoute();
            BuildRoute();
            ResetToStart();
        }

        // The baked route was laid along the roads without regard to scenery: the fountain, fences and trees stand on it.
        // Each stretch the cart would clip is re-routed with a small grid search that stays close to the road and keeps
        // `clearance` from scenery, then eased into a smooth curve. Bridges, the stops and the rest of the road stay as baked.
        private void RepairRoute()
        {
            int n = route.Length;
            var clips = new bool[n];   // clips[i]: the segment (i-1, i) clips scenery
            for (int i = 1; i < n; i++) clips[i] = SegmentClips(route[i - 1], route[i]);

            var result = new System.Collections.Generic.List<Vector3>(route);
            // Last run first, so earlier indices stay valid as stretches grow or shrink.
            for (int i = n - 1; i >= 1; i--)
            {
                if (!clips[i]) continue;
                int last = i;
                while (i > 1 && clips[i - 1]) i--;
                int from = Mathf.Max(0, i - 1 - 4), to = Mathf.Min(n - 1, last + 4);
                if (!Detour(result, from, to)) Debug.LogWarning($"TntCart: no clear detour for route points {from}-{to}.", this);
            }
            route = result.ToArray();
        }

        // Replaces list[from..to] (inclusive) with a path between the same ends that clears scenery.
        private bool Detour(System.Collections.Generic.List<Vector3> list, int from, int to)
        {
            for (int k = from; k <= to; k++)
            {
                if (OnBridge(list[k])) return false;
                foreach (var sp in stopPoints) if (Flat(list[k] - sp).sqrMagnitude < 25f) return false;
            }
            const float cell = 1f, pad = 10f;
            Vector3 lo = list[from], hi = list[from];
            for (int k = from; k <= to; k++) { lo = Vector3.Min(lo, list[k]); hi = Vector3.Max(hi, list[k]); }
            float x0 = lo.x - pad, z0 = lo.z - pad;
            int w = Mathf.CeilToInt((hi.x - lo.x + 2f * pad) / cell), h = Mathf.CeilToInt((hi.z - lo.z + 2f * pad) / cell);
            if (w * h > 14000) return false;

            var blocked = new sbyte[w * h];   // 0 unknown, 1 free, -1 blocked
            bool Free(int cx, int cz)
            {
                if (cx < 0 || cz < 0 || cx >= w || cz >= h) return false;
                int idx = cz * w + cx;
                if (blocked[idx] == 0)
                {
                    var c = new Vector3(x0 + (cx + .5f) * cell, 0f, z0 + (cz + .5f) * cell);
                    c.y = SurfaceY(c);
                    blocked[idx] = 1;
                    foreach (var col in Physics.OverlapSphere(c + Vector3.up * 1.2f, clearance, ~0, QueryTriggerInteraction.Ignore))
                        if (IsScenery(col, c)) { blocked[idx] = -1; break; }
                }
                return blocked[idx] > 0;
            }
            int Cx(Vector3 p) => Mathf.Clamp(Mathf.FloorToInt((p.x - x0) / cell), 0, w - 1);
            int Cz(Vector3 p) => Mathf.Clamp(Mathf.FloorToInt((p.z - z0) / cell), 0, h - 1);

            var start = list[from]; var goal = list[to];
            int sx = Cx(start), sz = Cz(start), gx = Cx(goal), gz = Cz(goal);
            blocked[sz * w + sx] = 1; blocked[gz * w + gx] = 1;

            // Cost = distance walked + a pull back towards the baked road, so the detour hugs it.
            float RoadPull(int cx, int cz)
            {
                var c = new Vector3(x0 + (cx + .5f) * cell, 0f, z0 + (cz + .5f) * cell);
                float best = float.MaxValue;
                for (int k = from; k <= to; k++) best = Mathf.Min(best, Flat(list[k] - c).sqrMagnitude);
                return Mathf.Sqrt(best);
            }

            var g = new float[w * h]; var parent = new int[w * h]; var closed = new bool[w * h];
            for (int k = 0; k < g.Length; k++) { g[k] = float.MaxValue; parent[k] = -1; }
            var open = new System.Collections.Generic.List<(float f, int id)>();
            g[sz * w + sx] = 0f; open.Add((0f, sz * w + sx));
            int goalId = gz * w + gx;
            while (open.Count > 0)
            {
                int bi = 0;
                for (int k = 1; k < open.Count; k++) if (open[k].f < open[bi].f) bi = k;
                int cur = open[bi].id; open.RemoveAt(bi);
                if (closed[cur]) continue;
                closed[cur] = true;
                if (cur == goalId) break;
                int cx = cur % w, cz = cur / w;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx, nz = cz + dz;
                        if (!Free(nx, nz)) continue;
                        if (dx != 0 && dz != 0 && (!Free(cx + dx, cz) || !Free(cx, cz + dz))) continue;   // no cutting corners
                        int id = nz * w + nx;
                        if (closed[id]) continue;
                        float ng = g[cur] + (dx != 0 && dz != 0 ? 1.414f : 1f) * cell + RoadPull(nx, nz) * 0.07f;
                        if (ng >= g[id]) continue;
                        g[id] = ng; parent[id] = cur;
                        float hx = nx - gx, hz = nz - gz;
                        open.Add((ng + Mathf.Sqrt(hx * hx + hz * hz) * cell, id));
                    }
            }
            if (!closed[goalId]) return false;

            var path = new System.Collections.Generic.List<Vector3>();
            for (int id = goalId; id >= 0; id = parent[id])
                path.Add(new Vector3(x0 + (id % w + .5f) * cell, 0f, z0 + (id / w + .5f) * cell));
            path.Reverse();
            path[0] = start; path[path.Count - 1] = goal;

            // Drop needless corners: keep a point only where the straight line onward would clip.
            var kept = new System.Collections.Generic.List<Vector3> { path[0] };
            int anchor = 0;
            for (int k = 2; k < path.Count; k++)
                if (SegmentClips(WithGround(path[anchor]), WithGround(path[k]))) { kept.Add(path[k - 1]); anchor = k - 1; }
            kept.Add(path[path.Count - 1]);

            // Resample every ~2 m, then ease the corners (a point only moves if the sweep to its neighbours stays clear).
            var pts = new System.Collections.Generic.List<Vector3> { kept[0] };
            for (int k = 1; k < kept.Count; k++)
            {
                float len = Flat(kept[k] - kept[k - 1]).magnitude;
                int steps = Mathf.Max(1, Mathf.RoundToInt(len / 2f));
                for (int s2 = 1; s2 <= steps; s2++) pts.Add(Vector3.Lerp(kept[k - 1], kept[k], s2 / (float)steps));
            }
            for (int pass = 0; pass < 6; pass++)
                for (int k = 1; k < pts.Count - 1; k++)
                {
                    var eased = (pts[k - 1] + pts[k] * 2f + pts[k + 1]) * 0.25f;
                    if (!SegmentClips(WithGround(pts[k - 1]), WithGround(eased)) && !SegmentClips(WithGround(eased), WithGround(pts[k + 1])))
                        pts[k] = eased;
                }
            for (int k = 0; k < pts.Count; k++) pts[k] = WithGround(pts[k]);
            pts[0] = start; pts[pts.Count - 1] = goal;

            list.RemoveRange(from, to - from + 1);
            list.InsertRange(from, pts);
            return true;
        }

        private Vector3 WithGround(Vector3 p) { p.y = SurfaceY(p); return p; }

        private bool IsScenery(Collider c, Vector3 at)
        {
            if (c is TerrainCollider || c.attachedRigidbody || c.transform.IsChildOf(transform)) return false;
            if (player && c.transform.IsChildOf(player)) return false;
            var br = c.GetComponentInParent<Destructible>();
            if (br && br.Type == Destructible.Kind.Bridge) return false;
            return c.bounds.max.y > at.y + 0.35f;   // ground-level lumps are not obstacles
        }

        private bool OnBridge(Vector3 p)
        {
            foreach (var h in Physics.RaycastAll(p + Vector3.up * 3f, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
            {
                var d = h.collider.GetComponentInParent<Destructible>();
                if (d && d.Type == Destructible.Kind.Bridge) return true;
            }
            return false;
        }

        // True if a cart-sized sweep along a to b hits scenery above the ground (not terrain, bridges, bodies or the cart).
        private bool SegmentClips(Vector3 a, Vector3 b)
        {
            a.y += 1.2f; b.y += 1.2f;
            var d = b - a;
            if (d.sqrMagnitude < 0.0001f) return false;
            foreach (var h in Physics.SphereCastAll(a, clearance * 0.8f, d.normalized, d.magnitude, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider is TerrainCollider || h.rigidbody || h.transform.IsChildOf(transform)) continue;
                if (player && h.transform.IsChildOf(player)) continue;
                var br = h.collider.GetComponentInParent<Destructible>();
                if (br && br.Type == Destructible.Kind.Bridge) continue;
                if (h.distance <= 0f && h.point == Vector3.zero) { if (h.collider.bounds.max.y < a.y - 0.8f) continue; return true; }
                if (h.point.y < b.y - 1.2f + 0.35f) continue;   // ground-level lump, not an obstacle
                return true;
            }
            return false;
        }

        // Cumulative length along the route and the distance of each pause point.
        private void BuildRoute()
        {
            cum = new float[route.Length];
            for (int i = 1; i < route.Length; i++) cum[i] = cum[i - 1] + Flat(route[i] - route[i - 1]).magnitude;
            stopS = new float[stopPoints.Length];
            for (int k = 0; k < stopPoints.Length; k++)
            {
                float best = float.MaxValue;
                for (int i = 0; i < route.Length; i++)
                {
                    float d = Flat(route[i] - stopPoints[k]).sqrMagnitude;
                    if (d < best) { best = d; stopS[k] = cum[i]; }
                }
            }
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // Point and heading at distance d along the route.
        private Vector3 Sample(float d, out Vector3 tangent)
        {
            d = Mathf.Clamp(d, 0f, cum[cum.Length - 1]);
            int i = System.Array.BinarySearch(cum, d);
            if (i < 0) i = ~i;
            i = Mathf.Clamp(i, 1, cum.Length - 1);
            float seg = Mathf.Max(0.0001f, cum[i] - cum[i - 1]);
            tangent = Flat(route[i] - route[i - 1]).normalized;
            return Vector3.Lerp(route[i - 1], route[i], (d - cum[i - 1]) / seg);
        }

        private void ResetToStart()
        {
            s = 0f; dir = 1; cur = 0f; dwellT = 3f; lastStop = -1;
            var p = Sample(0f, out var tg);
            yaw = Mathf.Atan2(tg.x, tg.z) * Mathf.Rad2Deg;
            pos = p; pos.y = SurfaceY(p);
            p.y = pos.y;
            ApplyPose(p, Quaternion.Euler(0f, yaw, 0f), true);
        }

        // Highest surface under (x, z): terrain, or a bridge deck. Moving bodies (incl. this cart) are ignored.
        private float SurfaceY(Vector3 p)
        {
            float best = float.MinValue;
            var hits = Physics.RaycastAll(new Vector3(p.x, p.y + 3f, p.z), Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (player && h.transform.IsChildOf(player)) continue;
                if (h.rigidbody || h.transform.IsChildOf(transform)) continue;
                best = Mathf.Max(best, h.point.y);
            }
            if (best == float.MinValue) { var t = Terrain.activeTerrain; best = t ? t.SampleHeight(p) + t.transform.position.y : p.y; }
            return best;
        }

        private void ApplyPose(Vector3 p, Quaternion r, bool teleport)
        {
            if (rb && !teleport) { rb.MovePosition(p); rb.MoveRotation(r); }
            else { transform.SetPositionAndRotation(p, r); if (rb) { rb.position = p; rb.rotation = r; } }
        }

        private void Update()
        {
            if (slowT > 0f) { slowT -= Time.unscaledDeltaTime; TimeSlow.Hold(0.3f); }
            switch (state)
            {
                case State.Roam: UpdateIgnition(); break;
                case State.Lit: UpdateLit(); break;
                case State.Gone:
                    goneT += Time.deltaTime;
                    if (goneT > respawnDelay) Respawn();
                    break;
            }
            if (horseRun > 0f) RunHorse();
            if (state != State.Gone) Animate(Time.deltaTime);
            float horseSpeed = horseRun > 0f ? 8f : cur;
            if (horse && horseSpeed > .6f && Time.time >= nextHooves)
            {
                nextHooves = Time.time + Mathf.Lerp(.78f, .46f, Mathf.InverseLerp(1f, 8f, horseSpeed));
                AudioManager.Play(SoundCue.Hooves, horse.position, .26f, 1f, 20f);
            }
        }

        private void FixedUpdate()
        {
            if (cum == null || state == State.Gone) return;
            if (state == State.Roam) Drive(Time.fixedDeltaTime);
            else Place(Time.fixedDeltaTime, 0f);
        }

        // Follows the road: speeds up, slows into each bridge, pauses, turns round at the ends. Nothing random.
        private void Drive(float dt)
        {
            float total = cum[cum.Length - 1];
            float target = speed;
            if (dwellT > 0f) { dwellT -= dt; target = 0f; }
            else
            {
                for (int k = 0; k < stopS.Length; k++)
                {
                    float ahead = (stopS[k] - s) * dir;
                    if (k == lastStop) { if (ahead < -3f) lastStop = -1; continue; }
                    if (ahead >= 0f && ahead < cur * cur / (2f * acceleration) + 0.5f) target = 0f;
                    if (ahead >= -0.3f && ahead < 0.5f && cur < 0.3f) { dwellT = dwell; lastStop = k; target = 0f; }
                }
                float end = dir > 0 ? total - s : s;
                if (end < cur * cur / (2f * acceleration) + 0.3f) target = 0f;
                if (end < 0.4f && cur < 0.3f) { dir = -dir; dwellT = dwell; lastStop = -1; }
            }

            Sample(s, out var tg);
            float want = Mathf.Atan2(tg.x * dir, tg.z * dir) * Mathf.Rad2Deg;
            if (Mathf.Abs(Mathf.DeltaAngle(yaw, want)) > 30f) target = 0f; // swing round first, then drive off

            cur = Mathf.MoveTowards(cur, target, acceleration * dt);
            s = Mathf.Clamp(s + dir * cur * dt, 0f, total);
            Place(dt, 100f);
        }

        // Stand on the ground (or bridge) at the route position and pitch with the slope.
        private void Place(float dt, float turnRate)
        {
            Vector3 p = Sample(s, out var tg);
            if (turnRate > 0f)
            {
                float want = Mathf.Atan2(tg.x * dir, tg.z * dir) * Mathf.Rad2Deg;
                yaw = Mathf.MoveTowardsAngle(yaw, want, turnRate * dt);
            }
            Vector3 f = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            float yFront = SurfaceY(p + f * 2.2f), yBack = SurfaceY(p - f * 2.2f);
            p.y = Mathf.Lerp(pos.y, (yFront + yBack) * 0.5f, 1f - Mathf.Exp(-10f * dt));
            pos = p;
            float pitch = -Mathf.Atan2(yFront - yBack, 4.4f) * Mathf.Rad2Deg;
            ApplyPose(p, Quaternion.Euler(pitch, yaw, 0f), false);
        }

        // Wheels roll with the ground speed, the load jostles, the horse walks in step.
        private void Animate(float dt)
        {
            float sp = speed > 0f ? Mathf.Clamp01(cur / speed) : 0f;
            sway += dt * (6f + 8f * sp);
            float deg = state == State.Roam ? dir * cur * dt / wheelRadius * Mathf.Rad2Deg : 0f;
            foreach (var w in wheels) if (w) w.Rotate(transform.right, deg, Space.World);
            for (int i = 0; i < crates.Length; i++)
            {
                if (!crates[i] || !crates[i].gameObject.activeSelf) continue;
                float ph = i * 1.7f;
                crates[i].localRotation = crateRot[i] * Quaternion.Euler(Mathf.Sin(sway + ph) * 1.4f * sp, 0f, Mathf.Cos(sway * 0.8f + ph) * 1.8f * sp);
            }
            if (horseAnim && horseRun <= 0f && state == State.Roam)
            {
                horseAnim.SetFloat("Vert", Mathf.MoveTowards(horseAnim.GetFloat("Vert"), sp, dt * 4f));
                horseAnim.SetFloat("State", 0f);
            }
        }

        // Pollen on the fuse: hold Space close to the cart.
        private bool PlayerNearFuse => player &&
            (player.position - transform.TransformPoint(fuseLocal)).sqrMagnitude < igniteRange * igniteRange;

        private void UpdateIgnition()
        {
            bool live = GameFlow.Instance == null || GameFlow.Instance.IsRunning; // not from the death cam, menus or cinematics
            bool held = live && Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
            charge = Mathf.Clamp01(charge + (PlayerNearFuse && held ? Time.deltaTime / chargeTime : -Time.deltaTime * 1.5f));
            if (charge >= 1f) Light();
        }

        private void Light()
        {
            state = State.Lit;
            fuse = fuseTime;
            charge = 0f;
            sparks = BlastFx.FuseSparks(transform, fuseLocal);
            AudioManager.Play(SoundCue.Zap, transform.TransformPoint(fuseLocal), .19f, .77f, 17f);
            HudNotice.Show("Fuse lit! Get clear!");
            if (horse) { horse.SetParent(null, true); horseRun = 4f; }
        }

        // The horse bolts off ahead of the cart.
        private void RunHorse()
        {
            horseRun -= Time.deltaTime;
            if (!horse) return;
            horse.position += horse.forward * (8f * Time.deltaTime);
            var p = horse.position; p.y = SurfaceY(p); horse.position = p;
            if (horseAnim) { horseAnim.SetFloat("Vert", 1f); horseAnim.SetFloat("State", 1f); }
            if (horseRun <= 0f) horse.gameObject.SetActive(false);
        }

        private void UpdateLit()
        {
            fuse -= Time.deltaTime;
            if (fuse <= 0f) Boom();
        }

        // Raised after the cart blows up. Scenarios can borrow the horse (a clone of it) from here.
        public static event System.Action<TntCart> Exploded;
        public Transform Horse => horse;

        private void Boom()
        {
            Vector3 c = transform.TransformPoint(fuseLocal);
            AudioManager.Play(SoundCue.Thunder, c, .78f, .86f, 65f);
            int houses = 0, trees = 0, bridges = 0;
            System.Action<Destructible> count = d =>
            {
                if (d.Type == Destructible.Kind.House) houses++;
                else if (d.Type == Destructible.Kind.Tree) trees++;
                else bridges++;
            };
            Destructible.Collapsed += count;
            Destructible.Blast(c, blastRadius, blastPower);
            Destructible.Collapsed -= count;
            BlastFx.Boom(c, blastRadius);
            BlastFx.Debris(new Bounds(c, new Vector3(2f, 1.5f, 4f)), cartMat, 12, c, blastPower, 20f);
            foreach (var h in hideOnBoom) if (h) h.gameObject.SetActive(false);
            foreach (var col in colliders) if (col) col.enabled = false;
            cur = 0f;
            if (sparks) Destroy(sparks);
            state = State.Gone;
            goneT = 0f;
            slowT = 1.0f;
            Exploded?.Invoke(this);
            var parts = new System.Collections.Generic.List<string>();
            if (houses > 0) parts.Add(houses + (houses == 1 ? " house" : " houses"));
            if (trees > 0) parts.Add(trees + (trees == 1 ? " tree" : " trees"));
            if (bridges > 0) parts.Add(bridges == 1 ? "a bridge" : bridges + " bridges");
            HudNotice.Show(parts.Count > 0 ? "BOOM!  Destroyed " + string.Join(", ", parts) : "BOOM!  Nothing but a crater");
        }

        private void Respawn()
        {
            foreach (var h in hideOnBoom) if (h) h.gameObject.SetActive(true);
            if (horse)
            {
                horse.SetParent(transform, false);
                horse.localPosition = horseLocalPos;
                horse.localRotation = horseLocalRot;
                horse.gameObject.SetActive(true);
            }
            foreach (var c in colliders) if (c) c.enabled = true;
            ResetToStart();
            charge = 0f;
            state = State.Roam;
            HudNotice.Show("A fresh TNT cart rolls into the village");
        }

        private void OnGUI()
        {
            float k = Screen.height / 1080f;
            if (state == State.Roam && (charge > 0.01f || PlayerNearFuse))
            {
                var style = new GUIStyle(GUI.skin.box) { fontSize = Mathf.RoundToInt(20 * k), alignment = TextAnchor.MiddleCenter };
                float cx = Screen.width * 0.5f, y = Screen.height - 130f * k;
                GUI.Box(new Rect(cx - 220 * k, y, 440 * k, 40 * k), "Hold SPACE  -  dust the fuse with pollen", style);
                var prev = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(new Rect(cx - 220 * k, y + 46 * k, 440 * k, 12 * k), Texture2D.whiteTexture);
                GUI.color = Color.Lerp(new Color(1f, 0.85f, 0.3f), new Color(1f, 0.35f, 0.15f), charge);
                GUI.DrawTexture(new Rect(cx - 218 * k, y + 48 * k, 436 * k * charge, 8 * k), Texture2D.whiteTexture);
                GUI.color = prev;
            }
            else if (state == State.Lit && Camera.main)
            {
                Vector3 sp = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 4.5f);
                if (sp.z > 0f)
                {
                    var style = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(54 * k), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                    style.normal.textColor = Mathf.Repeat(Time.time * 6f, 1f) > 0.5f ? new Color(1f, 0.25f, 0.15f) : new Color(1f, 0.85f, 0.3f);
                    GUI.Label(new Rect(sp.x - 150 * k, Screen.height - sp.y - 40 * k, 300 * k, 80 * k), "TNT  " + Mathf.Max(0f, fuse).ToString("0.0"), style);
                }
            }
        }
    }
}
