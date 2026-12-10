using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Tsukimi;
using TsukimiCode.UdonTools.Editor;
using VRC.Udon;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace VVBC.Toolchain
{
    // Development-only validator, independently deployed to clean consumers.
    public static class ToolchainValidation
    {
        const string Runtime = "Packages/org.vvbc.core/Runtime/";
        // recompile: compile every program again even when its asset already holds the program of
        // its current sources (for a suspected stale program; a full pass takes over 20 minutes).
        [Serializable] public class Request { public bool requireClean; public string scope; public bool recompile; }
        [Serializable] public class Report
        {
            public bool success;
            public string scope;
            public int programEntries;
            public int udonPrograms;
            // Of the udonPrograms: compiled by this validation, and found current and only verified.
            public int compiled;
            public int reused;
            public string[] errors;
            public string[] warnings;
            public string[] packages;
        }

        public static Report Validate(string requestPath, string resultPath)
        {
            var request = JsonUtility.FromJson<Request>(File.ReadAllText(requestPath));
            var errors = new List<string>();
            var warnings = new List<string>();
            var registered = PackageInfo.GetAllRegisteredPackages();
            var report = new Report { scope = request.scope,
                packages = registered.Select(p => p.name + "@" + p.version).OrderBy(p => p).ToArray() };
            Application.LogCallback receive = (message, trace, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors.Add(message);
                if (type == LogType.Warning) warnings.Add(message);
            };
            Application.logMessageReceived += receive;
            try
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                    throw new InvalidOperationException("Wait for Unity compilation/import to finish.");
                if (Application.unityVersion != "2022.3.22f1")
                    throw new InvalidOperationException("Unexpected Unity version.");
                foreach (var expected in new[] { "com.vrchat.worlds@3.10.6", "com.tsukimicode.udon-tools@0.10.2", "org.vvbc.assets@0.0.1", "black.kit.vrcui@0.14.2" })
                    if (!report.packages.Contains(expected)) throw new InvalidOperationException("Required package missing: " + expected);
                if (!registered.Any(p => p.name == "org.vvbc.core"))
                    throw new InvalidOperationException("Required core package missing.");
                if (request.requireClean && (registered.Any(p => p.name == "jp.shiranui-isuzu.unity-mcp") ||
                    Directory.Exists("Assets/VirtualVenueBaseballComponents") ||
                    AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name.IndexOf("UnityMCP", StringComparison.OrdinalIgnoreCase) >= 0)))
                    throw new InvalidOperationException("Consumer contains development project dependencies.");
                ValidateHomePlate();
                var assets = AssetDatabase.FindAssets("t:TsukimiProgramAsset", new[] { Runtime.TrimEnd('/') })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<TsukimiProgramAsset>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
                var scripts = AssetDatabase.FindAssets("t:MonoScript", new[] { Runtime.TrimEnd('/') })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid)))
                    .Where(s => !AssetDatabase.GetAssetPath(s).EndsWith(".Tests.cs", StringComparison.Ordinal)).ToArray();
                foreach (var script in scripts)
                {
                    var type = script.GetClass();
                    if (type == null || type.IsAbstract || type.ContainsGenericParameters || !typeof(TsukimiBehaviour).IsAssignableFrom(type)) continue;
                    report.programEntries++;
                    var programs = assets.Where(p => p.sourceCsScript == script).ToArray();
                    if (programs.Length != 1) throw new InvalidOperationException("Expected one Program Asset: " + AssetDatabase.GetAssetPath(script));
                    var program = programs[0];
                    if (!AssetDatabase.GetAssetPath(program).StartsWith(Runtime + "TsukimiProgramAssets/", StringComparison.Ordinal))
                        throw new InvalidOperationException("Program Asset outside canonical package path.");
                    if (!request.recompile && IsCurrent(program)) report.reused++;
                    else
                    {
                        if (!program.CompileFromSource())
                            throw new InvalidOperationException("T# compilation failed: " + string.Join("; ", program.lastDiagnostics));
                        report.compiled++;
                    }
                    var serialized = program.SerializedProgramAssetNoCreate;
                    if (serialized == null || serialized.RetrieveProgram() == null)
                        throw new InvalidOperationException("Actual serialized UdonProgram missing: " + script.name);
                    AssetDatabase.SaveAssetIfDirty(program);
                    report.udonPrograms++;
                }
                if (assets.Any(p => p.sourceCsScript == null || !scripts.Contains(p.sourceCsScript) ||
                    p.sourceCsScript.GetClass() == null || p.sourceCsScript.GetClass().IsAbstract ||
                    !typeof(TsukimiBehaviour).IsAssignableFrom(p.sourceCsScript.GetClass())))
                    throw new InvalidOperationException("Program Asset has missing/outside runtime source.");
                if (request.scope == "fixture" && report.programEntries == 0)
                    throw new InvalidOperationException("Fixture validation must compile an actual program.");
                report.success = errors.Count == 0 && report.udonPrograms == report.programEntries;
            }
            catch (Exception exception) { errors.Add(exception.ToString()); }
            finally
            {
                Application.logMessageReceived -= receive;
                report.errors = errors.ToArray();
                report.warnings = warnings.ToArray();
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(resultPath)));
                File.WriteAllText(resultPath, JsonUtility.ToJson(report, true) + "\n", new System.Text.UTF8Encoding(false));
            }
            return report;
        }

        // Whether the asset already holds the program of its current sources, so compiling it again
        // would only repeat the work: the last compile succeeded with the installed compiler, the
        // sources it sees are unchanged since (Tsukimi's own fingerprint), and the stored UdonProgram
        // is the one that compile wrote (same size). Unity compiles a program when its sources are
        // imported, so in a fresh consumer this holds only after a compile in that project: the
        // stored programs are not part of the package. Anything unclear compiles.
        private static bool IsCurrent(TsukimiProgramAsset program)
        {
            try
            {
                if (!program.UnchangedSinceLastCompile()) return false;
                var serialized = program.SerializedProgramAssetNoCreate;
                var stored = serialized != null ? serialized.RetrieveProgram() : null;
                return stored != null && stored.ByteCode != null && stored.ByteCode.Length > 0 &&
                    stored.ByteCode.Length == program.optBytesAfter;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ValidateHomePlate()
        {
            var core = AssetDatabase.LoadAssetAtPath<GameObject>(Runtime + "Prefabs/HomePlate.prefab");
            var visual = AssetDatabase.LoadAssetAtPath<GameObject>(Runtime + "Prefabs/HomePlateVisual.prefab");
            if (core == null || visual == null || PrefabUtility.GetPrefabAssetType(visual) != PrefabAssetType.Variant ||
                PrefabUtility.GetCorrespondingObjectFromSource(visual) != core)
                throw new InvalidOperationException("HomePlate Visual must be a variant of HomePlate.");
            foreach (var plate in new[] { core, visual })
            {
                var left = plate.transform.Find("BatterBoxLeft");
                var right = plate.transform.Find("BatterBoxRight");
                var colliders = plate.GetComponentsInChildren<Collider>(true);
                if (left == null || right == null || colliders.Length != 2 ||
                    colliders.Any(c => !(c is BoxCollider) || !c.isTrigger || (c.transform != left && c.transform != right)) ||
                    left.GetComponents<Collider>().Length != 1 || right.GetComponents<Collider>().Length != 1)
                    throw new InvalidOperationException("HomePlate must contain only two BatterBox trigger colliders.");
                var plateZone = plate.GetComponent<UdonBehaviour>();
                var leftBehaviour = left.GetComponent<UdonBehaviour>();
                var rightBehaviour = right.GetComponent<UdonBehaviour>();
                if (leftBehaviour == null || rightBehaviour == null || Reference(leftBehaviour, "homePlate") != plateZone ||
                    Reference(rightBehaviour, "homePlate") != plateZone)
                    throw new InvalidOperationException("HomePlate BatterBox references are invalid.");
            }
            var zone = core.GetComponent<UdonBehaviour>();
            var contact = core.transform.Find("ContactZone")?.GetComponent<UdonBehaviour>();
            var crossing = core.transform.Find("PitchCrossing")?.GetComponent<UdonBehaviour>();
            var phantom = core.transform.Find("BallPhantom")?.GetComponent<UdonBehaviour>();
            if (zone == null || zone.SyncMethod != VRC.SDKBase.Networking.SyncType.Manual || contact == null || crossing == null || phantom == null ||
                Reference(contact, "strikeZone") != zone || Reference(crossing, "zone") != zone ||
                Reference(crossing, "phantom") != phantom || Reference(zone, "contactListener") != contact || Reference(zone, "ball") != null)
                throw new InvalidOperationException("HomePlate internal references are invalid.");
            var phantomFilter = phantom.GetComponent<MeshFilter>();
            var phantomRenderer = phantom.GetComponent<MeshRenderer>();
            if (phantomFilter == null || phantomFilter.sharedMesh == null || phantomRenderer == null || phantomRenderer.sharedMaterial == null ||
                AssetDatabase.GetAssetPath(phantomFilter.sharedMesh) != "Packages/org.vvbc.assets/Runtime/Props/Models/Ball.fbx" ||
                AssetDatabase.GetAssetPath(phantomRenderer.sharedMaterial) != "Packages/org.vvbc.core/Runtime/Materials/MT_BallPhantom.mat")
                throw new InvalidOperationException("HomePlate phantom mesh or material is missing.");
            var size = phantomFilter.sharedMesh.bounds.size;
            var meshDiameter = Mathf.Max(size.x, size.y, size.z);
            if (meshDiameter <= 0f ||
                !phantom.publicVariables.TryGetVariableValue("meshDiameter", out float udonDiameter) ||
                Mathf.Abs(meshDiameter - udonDiameter) > meshDiameter * 0.0001f)
                throw new InvalidOperationException("HomePlate phantom mesh diameter is inconsistent.");
            foreach (var name in new[] { "HomeBase", "BatterBox" })
            {
                var child = visual.transform.Find("Visual/" + name);
                var filter = child != null ? child.GetComponent<MeshFilter>() : null;
                var renderer = child != null ? child.GetComponent<MeshRenderer>() : null;
                if (filter == null || filter.sharedMesh == null ||
                    AssetDatabase.GetAssetPath(filter.sharedMesh) != "Packages/org.vvbc.assets/Runtime/Props/Models/" + name + ".fbx" ||
                    renderer == null || renderer.sharedMaterials.Length == 0 || renderer.sharedMaterials.Any(m => m == null))
                    throw new InvalidOperationException("HomePlate visual model or material missing: " + name);
            }
        }

        private static UdonBehaviour Reference(UdonBehaviour behaviour, string symbol)
        {
            return behaviour.publicVariables.TryGetVariableValue(symbol, out UdonBehaviour actual) ? actual : null;
        }

        public static void Run()
        {
            var report = Validate("Assets/__VVBCValidation/request.json", "vvbc-validation-result.json");
            EditorApplication.Exit(report.success ? 0 : 1);
        }
    }
}
