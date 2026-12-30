using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;

namespace VVBC.Editor
{
    // Trajectory check of the automatic knock presets (docs/development/automatic-knock.md#presets).
    // Every preset is flown twice from the knock origin's frame (+Z centre field, +Y up, ground at
    // y = 0): once with the runtime's flight model alone (BallFlightModel, the same stepping as the
    // Ball's catch-up) up to the first ground contact, and once in an isolated PhysX scene that
    // repeats BallBehaviour's FixedUpdate (aerodynamic force each step, batted spin decay, spin
    // retention and rolling drag at a ground bounce) on a ground with the field's PhysicMaterial,
    // for the bounces and the roll. Nothing in the open scene is touched.
    internal static class KnockPresetVerifier
    {
        internal struct BallConfig
        {
            public float drag, magnus, spinHalfLife, bounceRetention, rollingDrag, radius, mass, step, originHeight;
            public PhysicMaterial ballMaterial, groundMaterial;
        }

        internal struct Result
        {
            public float firstContactTime, apex;
            public Vector3 firstContact;          // flight model
            public Vector3 physxFirstContact;     // PhysX run
            public float physxFirstContactTime;
            public Vector3 stop;                  // where the PhysX ball rests (or is after maxSeconds)
            public float stopTime;
            // Where the PhysX path is nearest the target (horizontal), its height and speed there.
            public float nearestDistance, heightAtNearest, speedAtNearest, timeAtNearest;
        }

        // The target of each preset: KnockMath.PresetTarget (shared with the T# tests).
        internal static Vector2 Target(int position, int type)
        {
            return KnockMath.PresetTarget(position, type);
        }

        internal static BallConfig DefaultConfig()
        {
            var config = new BallConfig
            {
                drag = 0.00622f, magnus = 0.00055f, spinHalfLife = 5f, bounceRetention = 0.4f, rollingDrag = 0.8f,
                radius = 0.0366f, mass = 0.145f, step = 0.02f, originHeight = 1f
            };
            foreach (string guid in AssetDatabase.FindAssets("t:PhysicMaterial"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var material = AssetDatabase.LoadAssetAtPath<PhysicMaterial>(path);
                if (material == null) continue;
                if (material.name == "Ball" && config.ballMaterial == null) config.ballMaterial = material;
                if (material.name == "NaturalGrass" && config.groundMaterial == null) config.groundMaterial = material;
            }
            return config;
        }

        // ---- Shot vectors (KnockMath, the runtime rules) ----

        internal static void ShotVectors(float speedKmh, float angle, float direction, float rpm, float roll,
            out Vector3 velocity, out Vector3 spin)
        {
            Vector3 forward = KnockMath.HorizontalForward(Vector3.forward, Vector3.right, Vector3.up);
            Vector3 d = KnockMath.LaunchDirection(forward, Vector3.up, angle, direction);
            velocity = d * (speedKmh / 3.6f);
            spin = KnockMath.SpinVector(d, Vector3.up, rpm, roll);
        }

        // ---- Flight model only ----

        internal static Result FlightModel(float speedKmh, float angle, float direction, float rpm, float roll, BallConfig c)
        {
            ShotVectors(speedKmh, angle, direction, rpm, roll, out Vector3 velocity, out Vector3 spin);
            var r = new Result();
            var state = new BallFlightState { position = new Vector3(0f, c.originHeight, 0f), velocity = velocity, spin = spin };
            r.apex = state.position.y;
            for (int i = 0; i < 3000; i++)
            {
                BallFlightState next = BallFlightModel.AdvanceDecayingSpin(state, state.spin, Physics.gravity, c.drag, c.magnus,
                    c.step, c.step, c.spinHalfLife);
                r.apex = Mathf.Max(r.apex, next.position.y);
                if (next.position.y <= c.radius)
                {
                    float f = (state.position.y - c.radius) / Mathf.Max(0.0001f, state.position.y - next.position.y);
                    r.firstContact = Vector3.Lerp(state.position, next.position, f);
                    r.firstContactTime = (i + f) * c.step;
                    return r;
                }
                state = next;
            }
            r.firstContact = state.position;
            r.firstContactTime = 60f;
            return r;
        }

        // ---- PhysX run (bounce and roll) ----

        internal static Result Simulate(float speedKmh, float angle, float direction, float rpm, float roll, BallConfig c,
            Vector2 target, float maxSeconds)
        {
            Result r = FlightModel(speedKmh, angle, direction, rpm, roll, c);
            ShotVectors(speedKmh, angle, direction, rpm, roll, out Vector3 velocity, out Vector3 spin);
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                PhysicsScene physics = scene.GetPhysicsScene();
                var ground = new GameObject("Ground");
                SceneManager.MoveGameObjectToScene(ground, scene);
                var box = ground.AddComponent<BoxCollider>();
                box.size = new Vector3(600f, 2f, 600f);
                box.center = new Vector3(0f, -1f, 0f);
                box.sharedMaterial = c.groundMaterial;
                var ball = new GameObject("Ball");
                SceneManager.MoveGameObjectToScene(ball, scene);
                ball.transform.position = new Vector3(0f, c.originHeight, 0f);
                var sphere = ball.AddComponent<SphereCollider>();
                sphere.radius = c.radius;
                sphere.sharedMaterial = c.ballMaterial;
                var body = ball.AddComponent<Rigidbody>();
                body.mass = c.mass;
                body.useGravity = true;
                body.drag = 0f;
                body.collisionDetectionMode = CollisionDetectionMode.Continuous;
                body.maxAngularVelocity = Mathf.Max(400f, spin.magnitude + 1f);
                body.angularDrag = BallFlightModel.AngularDragForHalfLife(c.spinHalfLife);
                body.velocity = BallFlightModel.BodyVelocity(velocity, spin, Physics.gravity, c.drag, c.magnus, c.step);
                body.angularVelocity = spin;
                float previousVy = velocity.y;
                bool grounded = false;
                r.nearestDistance = float.MaxValue;
                float stillFor = 0f;
                int steps = Mathf.CeilToInt(maxSeconds / c.step);
                for (int i = 0; i < steps; i++)
                {
                    Vector3 v = body.velocity;
                    body.AddForce(BallFlightModel.AerodynamicAcceleration(
                        BallFlightModel.ReferenceVelocity(v, body.angularVelocity, Physics.gravity, c.drag, c.magnus, c.step), body.angularVelocity, c.drag, c.magnus), ForceMode.Acceleration);
                    physics.Simulate(c.step);
                    float t = (i + 1) * c.step;
                    Vector3 p = body.position;
                    Vector3 nv = body.velocity;
                    // A ground contact this step: the upward impulse reverses the fall near the ground.
                    bool contact = p.y < c.radius + 0.03f && previousVy < -0.2f && nv.y > previousVy + 0.5f;
                    if (contact)
                    {
                        if (!grounded)
                        {
                            r.physxFirstContact = p;
                            r.physxFirstContactTime = t;
                        }
                        grounded = true;
                        body.angularVelocity *= c.bounceRetention;
                        body.angularDrag = c.rollingDrag;
                    }
                    previousVy = nv.y;
                    float distance = (new Vector2(p.x, p.z) - target).magnitude;
                    if (distance < r.nearestDistance)
                    {
                        r.nearestDistance = distance;
                        r.heightAtNearest = p.y;
                        r.speedAtNearest = nv.magnitude;
                        r.timeAtNearest = t;
                    }
                    stillFor = nv.magnitude < 0.15f ? stillFor + c.step : 0f;
                    r.stop = p;
                    r.stopTime = t;
                    if (stillFor > 0.3f) break;
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            return r;
        }

        // ---- Presets ----

        internal static float[] ReadTable(UdonBehaviour table, string name)
        {
            if (table == null) return null;
            if (table.publicVariables.TryGetVariableValue(name, out object value) && value is float[] values) return values;
            // Not overridden on this instance: the program's own initial value.
            var program = (table.programSource as TsukimiCode.UdonTools.Editor.TsukimiProgramAsset)?.SerializedProgramAsset?.RetrieveProgram();
            if (program == null || !program.SymbolTable.HasAddressForSymbol(name)) return null;
            return program.Heap.GetHeapVariable(program.SymbolTable.GetAddressFromSymbol(name)) as float[];
        }

        internal static string Report(float[][] t, BallConfig c)
        {
            var sb = new StringBuilder();
            sb.AppendLine("| Preset | km/h | angle | dir | rpm | roll | apex m | 1st contact (model) m / s | 1st contact (PhysX) m | nearest to target m (height, speed) | rest m | verdict |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
            int pass = 0;
            for (int preset = 0; preset < KnockPresetTableBehaviour.PresetCount; preset++)
            {
                int position = KnockMath.PresetPosition(preset), type = KnockMath.PresetType(preset);
                Vector2 target = Target(position, type);
                Result r = Simulate(t[0][preset], t[1][preset], t[2][preset], t[3][preset], t[4][preset], c, target, 20f);
                string verdict = Verdict(position, type, target, r);
                if (verdict.StartsWith("OK")) pass++;
                float firstDistance = new Vector2(r.firstContact.x, r.firstContact.z).magnitude;
                float restDistance = new Vector2(r.stop.x, r.stop.z).magnitude;
                sb.AppendLine("| " + KnockMath.PositionName(position) + " " + KnockMath.TypeName(type) + " | " + t[0][preset].ToString("F0") +
                    " | " + t[1][preset].ToString("F0") + " | " + t[2][preset].ToString("F1") + " | " + t[3][preset].ToString("F0") +
                    " | " + t[4][preset].ToString("F0") + " | " + r.apex.ToString("F1") + " | " + firstDistance.ToString("F1") + " / " +
                    r.firstContactTime.ToString("F2") + " | " + new Vector2(r.physxFirstContact.x, r.physxFirstContact.z).magnitude.ToString("F1") +
                    " | " + r.nearestDistance.ToString("F1") + " (" + r.heightAtNearest.ToString("F1") + " m, " + r.speedAtNearest.ToString("F1") +
                    " m/s) | " + restDistance.ToString("F1") + " | " + verdict + " |");
            }
            sb.AppendLine();
            sb.AppendLine(pass + " / " + KnockPresetTableBehaviour.PresetCount + " presets reach their target as their type.");
            return sb.ToString();
        }

        // The type check at the target (origin frame). Fly: lands within 4 m of it after a real
        // fly (apex 8 m or more). Liner: passes within 3 m of it below 3 m height, apex under 6 m,
        // or for an outfielder first touches down within 8 m of it. Grounder: touches down within
        // the first third of the way, apex under 2.5 m, then rolls to within 3 m of it (or past it).
        internal static string Verdict(int position, int type, Vector2 target, Result r)
        {
            Vector2 first = new Vector2(r.firstContact.x, r.firstContact.z);
            float range = target.magnitude;
            if (type == 0)
            {
                float miss = (first - target).magnitude;
                if (r.apex < 8f) return "NG: apex " + r.apex.ToString("F1");
                return miss <= 4f ? "OK (lands " + miss.ToString("F1") + " m off)" : "NG: lands " + miss.ToString("F1") + " m off";
            }
            if (type == 1)
            {
                if (r.apex > 6f) return "NG: apex " + r.apex.ToString("F1");
                bool outfield = position >= 6;
                if (outfield)
                {
                    float miss = (first - target).magnitude;
                    return miss <= 8f ? "OK (first bounce " + miss.ToString("F1") + " m off)" : "NG: first bounce " + miss.ToString("F1") + " m off";
                }
                if (r.nearestDistance <= 3f && r.heightAtNearest <= 3f) return "OK (" + r.heightAtNearest.ToString("F1") + " m high)";
                return "NG: nearest " + r.nearestDistance.ToString("F1") + " m at " + r.heightAtNearest.ToString("F1") + " m";
            }
            if (r.apex > 2.5f) return "NG: apex " + r.apex.ToString("F1");
            if (first.magnitude > Mathf.Max(3f, range * 0.4f)) return "NG: first contact " + first.magnitude.ToString("F1") + " m";
            if (r.nearestDistance <= 3f) return "OK (" + r.speedAtNearest.ToString("F1") + " m/s at target)";
            return "NG: nearest " + r.nearestDistance.ToString("F1") + " m";
        }

        // Minimum and maximum arrays per parameter (KnockMath order): the middle of each range is verified.
        private static readonly string[] MinArrays = { "speedMinKmh", "angleMin", "directionMin", "spinMinRpm", "rollMin" };
        private static readonly string[] MaxArrays = { "speedMaxKmh", "angleMax", "directionMax", "spinMaxRpm", "rollMax" };

        // Verifies the presets of the KnockPresetTable selected (or the first in the open scenes).
        [MenuItem("Tools/VVBC/Knock/Verify Presets")]
        internal static void VerifyMenu()
        {
            UdonBehaviour table = null;
            foreach (var udon in Object.FindObjectsOfType<UdonBehaviour>(true))
                if (udon.programSource != null && udon.programSource.name == "KnockPresetTableBehaviour")
                {
                    table = udon;
                    if (Selection.activeGameObject == udon.gameObject) break;
                }
            if (table == null)
            {
                Debug.LogWarning("[VVBC] No KnockPresetTable in the open scenes");
                return;
            }
            Debug.Log("[VVBC] Knock preset verification (" + table.name + ")\n" + VerifyTable(table));
        }

        internal static string VerifyTable(UdonBehaviour table)
        {
            var values = new float[5][];
            for (int i = 0; i < 5; i++)
            {
                float[] min = ReadTable(table, MinArrays[i]), max = ReadTable(table, MaxArrays[i]);
                if (min == null || min.Length < KnockPresetTableBehaviour.PresetCount) return "table incomplete: " + MinArrays[i];
                if (max == null || max.Length < KnockPresetTableBehaviour.PresetCount) return "table incomplete: " + MaxArrays[i];
                values[i] = new float[KnockPresetTableBehaviour.PresetCount];
                for (int p = 0; p < values[i].Length; p++) values[i][p] = KnockMath.RangeCenter(i, min[p], max[p]);
            }
            return Report(values, DefaultConfig());
        }

        // ---- Tuning helper (used once to fill the defaults; kept for re-tuning another field) ----

        // Speed (km/h) that makes the chosen measure meet the target, by bisection over [lo, hi].
        internal static float SolveSpeed(int type, float angle, float direction, float rpm, float roll, BallConfig c,
            Vector2 target, float lo, float hi)
        {
            float range = target.magnitude;
            for (int i = 0; i < 40; i++)
            {
                float mid = (lo + hi) * 0.5f;
                float reached;
                if (type == 2)
                {
                    Result r = Simulate(mid, angle, direction, rpm, roll, c, target, 20f);
                    reached = new Vector2(r.stop.x, r.stop.z).magnitude;
                }
                else reached = new Vector2(FlightModel(mid, angle, direction, rpm, roll, c).firstContact.x,
                    FlightModel(mid, angle, direction, rpm, roll, c).firstContact.z).magnitude;
                if (reached < range) lo = mid; else hi = mid;
            }
            return (lo + hi) * 0.5f;
        }

        internal static float DirectionTo(Vector2 target)
        {
            return Mathf.Atan2(target.x, target.y) * Mathf.Rad2Deg;
        }
    }
}
