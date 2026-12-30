using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Udon;
using VVBC.Locomotion;

namespace VVBC.Editor
{
    internal static partial class FieldingCoverage
    {
        // Flies batted balls in an isolated PhysX scene holding copies of the Ballpark's solid
        // colliders (those the ball's layer collides with), repeating BallBehaviour's FixedUpdate as
        // KnockPresetVerifier does, then decides each shot with the fielder and runner models.
        private sealed class Simulator : IDisposable
        {
            private struct Zone { public Matrix4x4 toLocal; public Vector3 center, half; }

            private readonly Run _run;
            private readonly Settings _s;
            private Scene _scene;
            private PhysicsScene _physics;
            private Rigidbody _body;
            private readonly List<Zone> _homeRunZones = new List<Zone>();
            private readonly List<Vector3> _path = new List<Vector3>(1024);
            private readonly float _step;
            private readonly float _ground;          // field height (home plate)
            private readonly float _runnerTime;

            public Simulator(Run run, Scene source)
            {
                _run = run;
                _s = run.settings;
                run.scenePath = source.path;
                _step = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
                ReadField(source);
                ReadValues(source);
                _ground = run.home.y;
                _runnerTime = _s.runnerReaction + RunningMath.TimeToCover(_s.baseDistance, _s.runnerMax, _s.runnerAcceleration, _s.runnerInitial);
                BuildScene(source);
            }

            // ---- Field frame from FairFoulFieldGeometry: home, first and third base ----

            private void ReadField(Scene source)
            {
                UdonBehaviour geometry = FindProgram(source, "FairFoulFieldGeometryBehaviour");
                Transform home = null, first = null, third = null;
                TryRead(geometry, "homePlate", ref home);
                TryRead(geometry, "firstBase", ref first);
                TryRead(geometry, "thirdBase", ref third);
                if (home == null || first == null || third == null)
                    throw new InvalidOperationException("FairFoulFieldGeometry with home plate and bases not found in " + source.name);
                Vector3 h = home.position;
                Vector3 mid = (first.position + third.position) * 0.5f - h;
                mid.y = 0f;
                Vector3 centre = mid.normalized;
                Vector3 right = Vector3.Cross(Vector3.up, centre);
                if (Vector3.Dot(first.position - h, right) < 0f) _run.notes.Add("first base is left of centre field: frame not as expected");
                _run.home = h;
                _run.centre = centre;
                _run.right = right;
                _run.firstBag = first.position;
                _run.fielders = new Vector3[Positions.Length];
                for (int i = 0; i < Positions.Length; i++)
                {
                    float d = Positions[i].depthFeet * FeetToMetres;
                    float a = Positions[i].angle * Mathf.Deg2Rad;
                    _run.fielders[i] = h + centre * (d * Mathf.Cos(a)) + right * (d * Mathf.Sin(a));
                }
                var zones = FindPrograms(source, "DeadBallZoneBehaviour");
                foreach (UdonBehaviour zone in zones)
                {
                    int kind = 0;
                    bool enabled = true;
                    BoxCollider box = null;
                    TryRead(zone, "zoneType", ref kind);
                    TryRead(zone, "zoneEnabled", ref enabled);
                    TryRead(zone, "box", ref box);
                    if (!enabled || box == null || kind != 1) continue;
                    _homeRunZones.Add(new Zone { toLocal = box.transform.worldToLocalMatrix, center = box.center, half = box.size * 0.5f });
                }
                _run.homeRunZones = _homeRunZones.Count;
                if (_homeRunZones.Count == 0) _run.notes.Add("no home run zone found: home runs are counted as outfield hits");
            }

            // ---- Ball, bat, throw and Locomotion values from the scene (Inspector defaults otherwise) ----

            private void ReadValues(Scene source)
            {
                UdonBehaviour ball = FindProgram(source, "BallBehaviour");
                if (ball != null)
                {
                    TryRead(ball, "dragCoefficient", ref _s.drag);
                    TryRead(ball, "magnusCoefficient", ref _s.magnus);
                    TryRead(ball, "battedSpinHalfLife", ref _s.battedSpinHalfLife);
                    TryRead(ball, "bounceSpinRetention", ref _s.bounceRetention);
                    TryRead(ball, "rollingAngularDrag", ref _s.rollingDrag);
                }
                else _run.notes.Add("BallBehaviour not found: Inspector defaults used for the ball");
                UdonBehaviour bat = FindProgram(source, "BatContactBehaviour");
                if (bat != null)
                {
                    TryRead(bat, "maxSpinRpm", ref _s.maxSpinRpm);
                    TryRead(bat, "spinCurve", ref _s.spinCurve);
                }
                else _run.notes.Add("BatContactBehaviour not found: 3000 rpm and the default curve used");
                if (_s.spinCurve == null)
                    _s.spinCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.22f, 0.623f), new Keyframe(1f, 1f));
                UdonBehaviour loco = FindProgram(source, "LocomotionBehaviour");
                if (loco != null)
                {
                    TryRead(loco, "maximumSpeed", ref _s.runnerMax);
                    TryRead(loco, "acceleration", ref _s.runnerAcceleration);
                    TryRead(loco, "initialSpeed", ref _s.runnerInitial);
                    TryRead(loco, "fielderMaximumSpeed", ref _s.fielderMax);
                    TryRead(loco, "fielderAcceleration", ref _s.fielderAcceleration);
                    TryRead(loco, "fielderInitialSpeed", ref _s.fielderInitial);
                }
                else _run.notes.Add("LocomotionBehaviour not found in the scene: Inspector defaults used for both profiles");
            }

            // ---- Preview scene with the solid colliders ----

            private void BuildScene(Scene source)
            {
                UdonBehaviour ballBehaviour = FindProgram(source, "BallBehaviour");
                int ballLayer = ballBehaviour != null ? ballBehaviour.gameObject.layer : 13;
                PhysicMaterial ballMaterial = null;
                if (ballBehaviour != null)
                {
                    var sphere = ballBehaviour.GetComponent<SphereCollider>();
                    if (sphere != null)
                    {
                        ballMaterial = sphere.sharedMaterial;
                        Vector3 scale = sphere.transform.lossyScale;
                        _s.ballRadius = sphere.radius * Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
                    }
                    var rb = ballBehaviour.GetComponent<Rigidbody>();
                    if (rb != null) _s.ballMass = rb.mass;
                }
                _scene = EditorSceneManager.NewPreviewScene();
                _physics = _scene.GetPhysicsScene();
                int count = 0;
                foreach (GameObject root in source.GetRootGameObjects())
                {
                    foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
                    {
                        if (!c.enabled || !c.gameObject.activeInHierarchy || c.isTrigger) continue;
                        if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
                        if (Physics.GetIgnoreLayerCollision(ballLayer, c.gameObject.layer)) continue;
                        if (c is TerrainCollider) { _run.notes.Add("terrain collider skipped: " + c.name); continue; }
                        Vector3 offset = c.bounds.center - _run.home;
                        offset.y = 0f;
                        if (offset.magnitude > 250f) continue;
                        if (Copy(c)) count++;
                    }
                }
                _run.colliders = count;
                var ball = new GameObject("Ball");
                SceneManager.MoveGameObjectToScene(ball, _scene);
                ball.layer = ballLayer;
                var collider = ball.AddComponent<SphereCollider>();
                collider.radius = _s.ballRadius;
                collider.sharedMaterial = ballMaterial;
                _body = ball.AddComponent<Rigidbody>();
                _body.mass = _s.ballMass;
                _body.useGravity = true;
                _body.drag = 0f;
                _body.collisionDetectionMode = CollisionDetectionMode.Continuous;
                _body.maxAngularVelocity = 1000f;
            }

            private bool Copy(Collider c)
            {
                var go = new GameObject(c.name);
                SceneManager.MoveGameObjectToScene(go, _scene);
                go.layer = c.gameObject.layer;
                go.transform.SetPositionAndRotation(c.transform.position, c.transform.rotation);
                go.transform.localScale = c.transform.lossyScale;
                Collider copy;
                switch (c)
                {
                    case BoxCollider b: { var n = go.AddComponent<BoxCollider>(); n.center = b.center; n.size = b.size; copy = n; break; }
                    case SphereCollider s: { var n = go.AddComponent<SphereCollider>(); n.center = s.center; n.radius = s.radius; copy = n; break; }
                    case CapsuleCollider k: { var n = go.AddComponent<CapsuleCollider>(); n.center = k.center; n.radius = k.radius; n.height = k.height; n.direction = k.direction; copy = n; break; }
                    case MeshCollider m:
                        {
                            if (m.sharedMesh == null) { UnityEngine.Object.DestroyImmediate(go); return false; }
                            var n = go.AddComponent<MeshCollider>(); n.sharedMesh = m.sharedMesh; n.convex = m.convex; copy = n; break;
                        }
                    default: UnityEngine.Object.DestroyImmediate(go); return false;
                }
                copy.sharedMaterial = c.sharedMaterial;
                return true;
            }

            public void Dispose()
            {
                if (_scene.IsValid()) EditorSceneManager.ClosePreviewScene(_scene);
            }

            // ---- One shot ----

            // Spin from the level-swing contact model (BallResultMath with a 0° attack angle):
            // launch L = 12 - 38 yn, so yn = (12 - L) / 38; topspin below 12°, backspin above,
            // maxSpinRpm x spinCurve(|yn|) about the bat's long axis (field right).
            private Vector3 Spin(float angle, out float rpm, out bool topspin)
            {
                float yn = Mathf.Clamp((12f - angle) / 38f, -1f, 1f);
                float ratio = Mathf.Clamp01(_s.spinCurve.Evaluate(Mathf.Abs(yn)));
                rpm = Mathf.Max(0f, _s.maxSpinRpm) * ratio;
                topspin = yn > 0f;
                float sign = yn > 0f ? 1f : yn < 0f ? -1f : 0f;
                // omega = +right gives topspin for a ball flying toward centre field (w x v points down).
                return _run.right * (sign * rpm * 2f * Mathf.PI / 60f);
            }

            private int _firstContact, _homeRun;

            private void Fly(Vector3 velocity, Vector3 spin)
            {
                _path.Clear();
                _firstContact = -1;
                _homeRun = -1;
                Vector3 start = _run.home + Vector3.up * _s.contactHeight;
                _body.position = start;
                _body.rotation = Quaternion.identity;
                _body.transform.SetPositionAndRotation(start, Quaternion.identity);
                _body.velocity = BallFlightModel.BodyVelocity(velocity, spin, Physics.gravity, _s.drag, _s.magnus, _step);
                _body.angularVelocity = spin;
                _body.angularDrag = BallFlightModel.AngularDragForHalfLife(_s.battedSpinHalfLife);
                _body.WakeUp();
                _path.Add(start);
                float previousVy = velocity.y;
                float still = 0f;
                int steps = Mathf.CeilToInt(_s.maxSeconds / _step);
                for (int i = 0; i < steps; i++)
                {
                    Vector3 v = _body.velocity;
                    _body.AddForce(BallFlightModel.AerodynamicAcceleration(
                        BallFlightModel.ReferenceVelocity(v, _body.angularVelocity, Physics.gravity, _s.drag, _s.magnus, _step), _body.angularVelocity, _s.drag, _s.magnus), ForceMode.Acceleration);
                    _physics.Simulate(_step);
                    Vector3 p = _body.position;
                    Vector3 nv = _body.velocity;
                    _path.Add(p);
                    int k = _path.Count - 1;
                    // A contact this step (ground, mound, fence): the upward impulse reverses the fall, or
                    // any sudden change of velocity against a surface while still airborne.
                    bool contact = (previousVy < -0.2f && nv.y > previousVy + 0.5f)
                        || (nv - v).magnitude > 3f + 9.81f * _step * 2f;
                    if (contact)
                    {
                        if (_firstContact < 0) _firstContact = k;
                        _body.angularVelocity *= _s.bounceRetention;
                        _body.angularDrag = _s.rollingDrag;
                    }
                    if (_homeRun < 0 && _firstContact < 0 && InHomeRunZone(p)) { _homeRun = k; break; }
                    previousVy = nv.y;
                    still = nv.magnitude < 0.15f ? still + _step : 0f;
                    if (still > 0.3f || p.y < _ground - 5f) break;
                }
            }

            private bool InHomeRunZone(Vector3 p)
            {
                foreach (Zone z in _homeRunZones)
                {
                    Vector3 l = z.toLocal.MultiplyPoint3x4(p) - z.center;
                    if (Mathf.Abs(l.x) <= z.half.x && Mathf.Abs(l.y) <= z.half.y && Mathf.Abs(l.z) <= z.half.z) return true;
                }
                return false;
            }

            // Catch range around the body: a cylinder of radius r up to cylinderTop, then a hemisphere
            // centred there up to reachTop; -1 above it.
            private float Reach(float height)
            {
                if (height <= _s.cylinderTop) return _s.reachRadius;
                if (height > _s.reachTop) return -1f;
                float h = (height - _s.cylinderTop) / Mathf.Max(0.0001f, _s.reachTop - _s.cylinderTop) * _s.reachRadius;
                return Mathf.Sqrt(Mathf.Max(0f, _s.reachRadius * _s.reachRadius - h * h));
            }

            // Running still needed to reach sample k from fielder f (metres), or -1 when it is out of reach in height.
            private float Need(int f, int k)
            {
                Vector3 p = _path[k];
                float reach = Reach(p.y - _ground);
                if (reach < 0f) return -1f;
                Vector3 d = p - _run.fielders[f];
                d.y = 0f;
                return Mathf.Max(0f, d.magnitude - reach);
            }

            private float At(int k) => k * _step;

            // Seconds to spare at sample k (negative: too late); NaN when out of reach in height.
            private float Slack(int f, int k)
            {
                float need = Need(f, k);
                if (need < 0f) return float.NaN;
                if (need <= 0f) return At(k) - 0f;
                return At(k) - _s.Reaction - RunningMath.TimeToCover(need, _s.fielderMax, _s.fielderAcceleration, _s.fielderInitial);
            }

            private bool Reaches(int f, int k)
            {
                float need = Need(f, k);
                if (need < 0f) return false;
                if (need <= 0f) return true;
                float available = At(k) - _s.Reaction;
                return available > 0f && RunningMath.Distance(available, _s.fielderMax, _s.fielderAcceleration, _s.fielderInitial) >= need;
            }

            public Shot Evaluate(float speed, float angle, float spray)
            {
                var shot = new Shot { speed = speed, angle = angle, spray = spray, type = TypeOf(angle), tRunner = _runnerTime };
                Vector3 direction = KnockMath.LaunchDirection(_run.centre, Vector3.up, angle, spray);
                Vector3 spin = Spin(angle, out shot.spinRpm, out shot.topspin);
                Fly(direction * (speed / 3.6f), spin);
                int last = _path.Count - 1;
                int airEnd = _firstContact >= 0 ? _firstContact : _homeRun >= 0 ? _homeRun : last + 1;
                if (_firstContact >= 0)
                {
                    shot.firstContact = Field(_path[_firstContact]);
                    shot.firstContactTime = At(_firstContact);
                }

                // In the air: the earliest fielder to reach the ball catches it.
                int catcher = -1, catchK = int.MaxValue;
                float bestDeficit = float.PositiveInfinity;
                for (int f = 0; f < Positions.Length; f++)
                {
                    for (int k = 1; k < airEnd && k <= last; k++)
                    {
                        float slack = Slack(f, k);
                        if (!float.IsNaN(slack) && -slack < bestDeficit) { bestDeficit = -slack; shot.airBest = Positions[f].name; }
                        if (k < catchK && Reaches(f, k)) { catchK = k; catcher = f; break; }
                    }
                }
                shot.airDeficit = float.IsPositiveInfinity(bestDeficit) ? float.NaN : bestDeficit;
                if (catcher >= 0)
                {
                    Decide(shot, catcher, catchK);
                    shot.reason = Caught;
                    shot.hit = false;
                    return shot;
                }
                if (_homeRun >= 0)
                {
                    shot.reason = HomeRun;
                    shot.hit = true;
                    shot.fieldPoint = Field(_path[_homeRun]);
                    return shot;
                }

                // On the ground: the earliest fielder to reach it fields it.
                int fielder = -1, fieldK = int.MaxValue;
                int from = Mathf.Max(1, airEnd);
                for (int f = 0; f < Positions.Length; f++)
                    for (int k = from; k <= last && k < fieldK; k++)
                        if (Reaches(f, k)) { fieldK = k; fielder = f; break; }

                if (fielder < 0)
                {
                    shot.hit = true;
                    shot.fieldPoint = Field(_path[last]);
                    shot.reason = Behind(shot, Nearest(_path[_firstContact >= 0 ? _firstContact : last])) ? OverHead : ThroughGap;
                    return shot;
                }
                Decide(shot, fielder, fieldK);
                if (Positions[fielder].outfield)
                {
                    shot.hit = true;
                    shot.reason = Behind(shot, fielder) ? OverHead : ThroughGap;
                    return shot;
                }

                // An infielder: transfer and throw to first (the first baseman runs to the bag himself).
                Vector3 at = _path[fieldK];
                at.y = _ground;
                Vector3 bag = _run.firstBag;
                if (Positions[fielder].name == "1B")
                {
                    Vector3 d = bag - at;
                    d.y = 0f;
                    shot.tTransfer = 0f;
                    shot.tThrow = RunningMath.TimeToCover(d.magnitude, _s.fielderMax, _s.fielderAcceleration, _s.fielderInitial);
                }
                else
                {
                    shot.tTransfer = _s.transfer;
                    shot.tThrow = ThrowTime(at, bag);
                }
                shot.tOut = shot.tBall + shot.tTransfer + shot.tThrow;
                shot.margin = shot.tRunner - shot.tOut;
                shot.hit = !(shot.tOut < shot.tRunner);
                shot.reason = shot.hit ? InfieldHit : GroundOut;
                return shot;
            }

            private void Decide(Shot shot, int f, int k)
            {
                shot.fielder = Positions[f].name;
                shot.tBall = At(k);
                shot.fieldPoint = Field(_path[k]);
                float need = Mathf.Max(0f, Need(f, k));
                shot.tRun = need > 0f ? RunningMath.TimeToCover(need, _s.fielderMax, _s.fielderAcceleration, _s.fielderInitial) : 0f;
                shot.tSlack = Slack(f, k);
            }

            // The first ground contact is farther from home than the fielder.
            private bool Behind(Shot shot, int f)
            {
                if (_firstContact < 0 || f < 0) return false;
                return Horizontal(_path[_firstContact] - _run.home) > Horizontal(_run.fielders[f] - _run.home);
            }

            private int Nearest(Vector3 p)
            {
                int best = -1;
                float distance = float.MaxValue;
                for (int f = 0; f < Positions.Length; f++)
                {
                    float d = Horizontal(p - _run.fielders[f]);
                    if (d < distance) { distance = d; best = f; }
                }
                return best;
            }

            private static float Horizontal(Vector3 v) { v.y = 0f; return v.magnitude; }

            // Field coordinates in metres: x toward first base side (right), y toward centre field.
            private Vector2 Field(Vector3 p)
            {
                Vector3 d = p - _run.home;
                return new Vector2(Vector3.Dot(d, _run.right), Vector3.Dot(d, _run.centre));
            }

            // The production throw: FieldingMath.SolveLaunchElevation's elevation at throwKmh, flown
            // with the same steps (PredictThrowHeight) until it passes the bag's distance.
            private float ThrowTime(Vector3 at, Vector3 bag)
            {
                Vector3 d = bag - at;
                d.y = 0f;
                float distance = d.magnitude;
                float speed = _s.throwKmh / 3.6f;
                if (distance < 0.05f) return 0f;
                float height = (bag.y + _s.bagHeight) - (at.y + _s.releaseHeight);
                float gravity = -Physics.gravity.y;
                Vector4 solved = FieldingMath.SolveLaunchElevation(speed, distance, height, _s.drag, _s.magnus, _s.throwSpinRpm,
                    _s.throwSpinHalfLife, gravity, _step, _s.throwMaxElevation, -_s.releaseHeight);
                float radians = solved.x * Mathf.Deg2Rad;
                float vx = speed * Mathf.Cos(radians), vy = speed * Mathf.Sin(radians), x = 0f;
                float spinRate = _s.throwSpinRpm * 2f * Mathf.PI / 60f;
                float decay = _s.throwSpinHalfLife > 0f ? Mathf.Pow(0.5f, _step / _s.throwSpinHalfLife) : 1f;
                float lift = _s.magnus * _step * spinRate;
                for (int i = 0; i < 2048; i++)
                {
                    float dragSpeed = _s.drag * _step * Mathf.Sqrt(vx * vx + vy * vy);
                    float nextVx = vx - dragSpeed * vx - lift * vy;
                    vy = vy - gravity * _step - dragSpeed * vy + lift * vx;
                    vx = nextVx;
                    float previous = x;
                    x += vx * _step;
                    lift *= decay;
                    if (x >= distance) return (i + (distance - previous) / Mathf.Max(0.000001f, x - previous)) * _step;
                    if (vx <= 0f) break;
                }
                return distance / speed;
            }
        }
    }
}
