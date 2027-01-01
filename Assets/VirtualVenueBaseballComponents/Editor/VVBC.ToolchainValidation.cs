using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Tsukimi;
using TsukimiCode.Uasm;
using TsukimiCode.UdonTools.Editor;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;
using VRC.Udon.Editor;
using VRC.Udon.UAssembly.Assembler;
using VRC.Udon.UAssembly.Interfaces;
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
            // Of the compiled: the asset was up to date, but the stored UdonProgram was not the one it
            // describes (a leftover from before a pull). Each entry is the program and the first difference.
            public string[] stale;
            public string[] errors;
            public string[] warnings;
            public string[] packages;
        }

        public static Report Validate(string requestPath, string resultPath)
        {
            var request = JsonUtility.FromJson<Request>(File.ReadAllText(requestPath));
            var errors = new List<string>();
            var warnings = new List<string>();
            var stale = new List<string>();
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
                foreach (var expected in new[] { "com.vrchat.worlds@3.10.7", "com.tsukimicode.udon-tools@0.11.0", "org.vvbc.assets@0.0.1", "black.kit.vrcui@0.14.2" })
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
                    if (!request.recompile && IsCurrent(program, stale)) report.reused++;
                    else
                    {
                        if (!program.CompileFromSource())
                            throw new InvalidOperationException("T# compilation failed: " + string.Join("; ", program.lastDiagnostics));
                        report.compiled++;
                        var left = StoredDifference(program);
                        if (left != null)
                            throw new InvalidOperationException("The stored UdonProgram differs from its Program Asset after a compile: " +
                                script.name + ": " + left);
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
                report.stale = stale.ToArray();
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(resultPath)));
                File.WriteAllText(resultPath, JsonUtility.ToJson(report, true) + "\n", new System.Text.UTF8Encoding(false));
            }
            return report;
        }

        // Whether the asset already holds the program of its current sources, so compiling it again
        // would only repeat the work: the last compile succeeded with the installed compiler, the
        // sources it sees are unchanged since (Tsukimi's own fingerprint), and the stored UdonProgram
        // is the one that compile wrote. Unity compiles a program when its sources are imported, so in
        // a fresh consumer this holds only after a compile in that project: the stored programs are
        // not part of the package. Anything unclear compiles.
        // The fingerprint is in the Program Asset, which Git tracks; the stored program is not tracked.
        // A pull therefore brings an asset that says "compiled" next to the program of the old sources,
        // and neither Unity nor Tsukimi compiles it again. Its size can be the same (a changed constant).
        private static bool IsCurrent(TsukimiProgramAsset program, List<string> stale)
        {
            try
            {
                if (!program.UnchangedSinceLastCompile()) return false;
                var difference = StoredDifference(program);
                if (difference != null) stale.Add(program.name + ": " + difference);
                return difference == null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // The first difference between the stored UdonProgram and the one the asset describes, or null.
        private static string StoredDifference(TsukimiProgramAsset program)
        {
            var serialized = program.SerializedProgramAssetNoCreate;
            var stored = serialized != null ? serialized.RetrieveProgram() : null;
            if (stored == null || stored.ByteCode == null) return "no stored program";
            var assembly = new SerializedObject(program).FindProperty("udonAssembly").stringValue;
            return Difference(Assemble(assembly, program.optAfterInject), stored);
        }

        // The program of a Program Asset's text, as the compile builds it: the assembled text, then the
        // values that the text cannot hold (bool, double, string, arrays, ...) from the asset's own table.
        private static IUdonProgram Assemble(string assembly, string[] injected)
        {
            var parsed = UasmParser.Parse(assembly);
            UasmParser.ApplyInjectTable(parsed, injected);
            var program = new UAssemblyAssembler(new HeapFactory(UdonHeapCapacity.ForAssembly(parsed)), new TypeResolver()).Assemble(assembly);
            foreach (var value in HeapInjectValues.Resolve(parsed, UdonEditorManager.Instance.GetTypeFromTypeString))
            {
                if (value.Error != null) throw new InvalidOperationException(value.Slot.Name + ": " + value.Error);
                program.Heap.SetHeapVariable(program.SymbolTable.GetAddressFromSymbol(value.Slot.Name), value.Value, value.ValueType);
            }
            return program;
        }

        private static string Difference(IUdonProgram expected, IUdonProgram stored)
        {
            if (!expected.ByteCode.SequenceEqual(stored.ByteCode)) return "byte code";
            if (!SameSymbols(expected.EntryPoints, stored.EntryPoints)) return "entry points";
            if (!SameSymbols(expected.SymbolTable, stored.SymbolTable)) return "symbols";
            foreach (var symbol in expected.SymbolTable.GetSymbols())
            {
                var address = expected.SymbolTable.GetAddressFromSymbol(symbol);
                if (expected.Heap.GetHeapVariableType(address) != stored.Heap.GetHeapVariableType(address)) return symbol + " (type)";
                object want = expected.Heap.GetHeapVariable(address), have = stored.Heap.GetHeapVariable(address);
                // Assets that the compiler generated (GPU materials, model weights) are written into the
                // program only, not into the asset's text or table.
                if (want == null && (have is UnityEngine.Object || have is VRC.SDKBase.VRCUrl[])) continue;
                if (!SameValue(want, have)) return want is Array ? symbol + " (array)" : symbol + " is " + (have ?? "null") + ", not " + (want ?? "null");
            }
            return null;
        }

        private static bool SameSymbols(IUdonSymbolTable expected, IUdonSymbolTable stored)
        {
            return expected.GetSymbols().OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(stored.GetSymbols().OrderBy(s => s, StringComparer.Ordinal)) &&
                expected.GetExportedSymbols().OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(stored.GetExportedSymbols().OrderBy(s => s, StringComparer.Ordinal)) &&
                expected.GetSymbols().All(s => expected.GetAddressFromSymbol(s) == stored.GetAddressFromSymbol(s));
        }

        private static bool SameValue(object expected, object stored)
        {
            if (expected is Array a && stored is Array b)
            {
                if (a.GetType() != b.GetType() || a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++)
                    if (!SameValue(a.GetValue(i), b.GetValue(i))) return false;
                return true;
            }
            // "this": the object is filled in at run time, so only its type is in the program.
            if (expected is UdonGameObjectComponentHeapReference self && stored is UdonGameObjectComponentHeapReference other)
                return self.type == other.type;
            return Equals(expected, stored);
        }

        // The SDK's default heap has 512 slots; VVBC programs need more.
        private sealed class HeapFactory : IUdonHeapFactory
        {
            private readonly uint size;
            public HeapFactory(uint size) { this.size = size; }
            public IUdonHeap ConstructUdonHeap() { return new UdonHeap(size); }
            public IUdonHeap ConstructUdonHeap(uint heapSize) { return new UdonHeap(heapSize); }
        }

        private sealed class TypeResolver : IUAssemblyTypeResolver
        {
            public Type GetTypeFromTypeString(string typeString) { return UdonEditorManager.Instance.GetTypeFromTypeString(typeString); }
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
