using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.SceneManagement;
using WasimDevelopment.UnityMcpBridge;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    /// <summary>
    /// Local-only review queue. MCP handlers can create proposals but cannot apply/reject them.
    /// Persistent Applying status is never replayed after a domain reload.
    /// </summary>
    internal static class ProBuilderProposalStore
    {
        private static readonly string DirectoryPath =
            Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library", "MCP2UNITYProBuilder");
        private static readonly string IndexPath = Path.Combine(DirectoryPath, "proposals.json");
        private static JArray _records;

        private static JArray Records
        {
            get
            {
                if (_records != null) return _records;
                _records = File.Exists(IndexPath) ? JArray.Parse(File.ReadAllText(IndexPath)) : new JArray();
                bool changed = false;
                foreach (JObject record in _records.OfType<JObject>())
                {
                    if ((string)record["status"] != "Applying") continue;
                    record["status"] = "RecoveryRequired";
                    record["message"] = "Unity domain reloaded during apply. Inspect mesh and Undo history manually; operation was not replayed.";
                    changed = true;
                }
                if (changed) Save();
                return _records;
            }
        }

        private static void Save()
        {
            Directory.CreateDirectory(DirectoryPath);
            // A unique temp file prevents an interrupted prior write from blocking the queue.
            string tempPath = IndexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, Records.ToString(Formatting.Indented));
                if (!File.Exists(IndexPath))
                {
                    File.Move(tempPath, IndexPath);
                }
                else
                {
                    try { File.Replace(tempPath, IndexPath, null); }
                    catch (IOException)
                    {
                        // Some Windows/Unity file-system combinations reject File.Replace.
                        // Retain a functional reviewed queue instead of leaving status Applying.
                        File.Copy(tempPath, IndexPath, true);
                    }
                }
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
        }

        private static string HashScene(Scene scene)
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            string full = Path.GetFullPath(Path.Combine(root, scene.path));
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(full))).Replace("-", "").ToLowerInvariant();
        }

        private static Scene CheckedScene(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath) ||
                !scenePath.StartsWith("Assets/", StringComparison.Ordinal) ||
                !scenePath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A saved scene under Assets/ is required.");
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            if (!scene.IsValid() || !scene.isLoaded || scene.isDirty)
                throw new InvalidOperationException("The target scene must be loaded, saved, and clean before proposing or applying a ProBuilder change.");
            string root = Path.GetDirectoryName(Application.dataPath);
            if (!File.Exists(Path.Combine(root, scenePath)))
                throw new InvalidOperationException("Scene file does not exist on disk.");
            return scene;
        }

        private static void ValidateSummary(string summary)
        {
            if (string.IsNullOrWhiteSpace(summary) || summary.Length > 500)
                throw new ArgumentException("Provide a summary of 1-500 characters.");
        }

        private static Vector3 Vector(JToken token, Vector3 fallback, bool positive, string key)
        {
            if (token == null) return fallback;
            JObject obj = token as JObject;
            if (obj == null) throw new ArgumentException(key + " must be a vector object.");
            float x = Component(obj, "x", positive, key);
            float y = Component(obj, "y", positive, key);
            float z = Component(obj, "z", positive, key);
            return new Vector3(x, y, z);
        }

        private static float Component(JObject obj, string component, bool positive, string key)
        {
            JToken value = obj[component];
            if (value == null || (value.Type != JTokenType.Float && value.Type != JTokenType.Integer))
                throw new ArgumentException(key + "." + component + " must be a number.");
            float n = value.Value<float>();
            if (float.IsNaN(n) || float.IsInfinity(n) ||
                (positive ? n < 0.01f || n > 100f : Mathf.Abs(n) > 10000f))
                throw new ArgumentException(key + "." + component + " is outside its safe range.");
            return n;
        }

        internal static ProBuilderMesh ResolveMesh(string targetId, bool requireStableScene)
        {
            GameObject go;
            if (string.IsNullOrWhiteSpace(targetId))
            {
                if (requireStableScene)
                    throw new ArgumentException("A saved GlobalObjectId from inspect_mesh is required.");
                go = Selection.activeGameObject;
            }
            else
            {
                if (!GlobalObjectId.TryParse(targetId, out GlobalObjectId id))
                    throw new ArgumentException("targetId must be a valid Unity GlobalObjectId.");
                go = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as GameObject;
            }
            if (go == null) throw new InvalidOperationException("No matching GameObject; select a ProBuilder object or specify its GlobalObjectId.");
            ProBuilderMesh mesh = go.GetComponent<ProBuilderMesh>();
            if (mesh == null) throw new InvalidOperationException("The target GameObject does not contain a ProBuilderMesh.");
            if (requireStableScene)
            {
                if (EditorUtility.IsPersistent(go) || PrefabUtility.IsPartOfPrefabInstance(go))
                    throw new InvalidOperationException("This release does not modify prefab assets or prefab instances.");
                CheckedScene(go.scene.path);
            }
            return mesh;
        }

        private static JObject Enqueue(JObject record)
        {
            if (Records.OfType<JObject>().Count(r => (string)r["status"] == "Pending") >= 20)
                throw new InvalidOperationException("There are 20 pending ProBuilder proposals. Review them in Unity first.");
            record["id"] = Guid.NewGuid().ToString("N").Substring(0, 12);
            record["status"] = "Pending";
            record["createdUtc"] = DateTime.UtcNow.ToString("O");
            Records.Add(record);
            Save();
            // A failed notification must never invalidate an already-persisted proposal.
            try { ProBuilderReviewWindow.NotifyNewProposal(); }
            catch (Exception ex)
            {
                Debug.LogWarning("[MCP2UNITY ProBuilder] Proposal saved, but the review window could not be opened automatically: " + ex.Message);
            }
            return new JObject { ["proposalId"] = record["id"], ["status"] = "Pending",
                ["requiresLocalApproval"] = true, ["reviewWindow"] = "Window > MCP2UNITY > ProBuilder Reviews" };
        }

        // Generic scratch-profile builder. The source mesh supplies bounding-box
        // dimensions ONLY; no original vertices/faces/mesh assets are duplicated.
        internal static JToken ProposeContour(JObject args)
        {
            McpExtensionRegistry.RequireReviewedEditPermission();
            return QueueContour(args);
        }

        // This entry point is callable ONLY from our local Unity Editor review
        // window. It queues a proposal, never creates or changes scene geometry.
        internal static JToken ProposeContourLocally(JObject args)
        {
            return QueueContour(args);
        }

        internal static JToken ProposeCurvedHelmetLocally(JObject args)
        {
            return QueueContour(args, "curved_helmet", "create_curved_helmet_from_scratch");
        }

        private static JToken QueueContour(JObject args, string kind = "contour",
            string action = "create_contour_from_scratch")
        {
            ProBuilderContourTools.Validate(args);
            var reference = ProBuilderContourTools.GetReference(new JObject {
                ["sourceId"] = (string)args["sourceId"]
            });
            Scene scene = CheckedScene(reference.scene.path);
            return Enqueue(new JObject {
                ["kind"] = kind, ["action"] = action,
                ["summary"] = (string)args["summary"],
                ["name"] = (string)args["name"],
                ["sourceId"] = (string)args["sourceId"],
                ["scenePath"] = scene.path, ["sceneSha256"] = HashScene(scene),
                ["arguments"] = args.DeepClone()
            });
        }

        internal static JToken ProposeCreate(JObject args)
        {
            McpExtensionRegistry.RequireReviewedEditPermission();
            string summary = (string)args["summary"];
            ValidateSummary(summary);

            string shape = (string)args["shape"];
            if (string.IsNullOrEmpty(shape) ||
                !new[] { "Cube", "Cylinder", "Plane", "Sphere", "Stair", "Prism", "CurvedStair", "Door", "Pipe", "Cone", "Sprite", "Arch", "Torus" }.Contains(shape))
                throw new ArgumentException("Unsupported ProBuilder primitive shape.");
            string name = (string)args["name"];
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Contains("/") || name.Contains("\\"))
                throw new ArgumentException("Provide a name of 1-100 characters without path separators.");

            Vector3 position = Vector(args["position"], Vector3.zero, false, "position");
            Vector3 scale = Vector(args["scale"], Vector3.one, true, "scale");
            Scene scene = CheckedScene(SceneManager.GetActiveScene().path);
            return Enqueue(new JObject
            {
                ["kind"] = "create", ["summary"] = summary,
                ["scenePath"] = scene.path, ["sceneSha256"] = HashScene(scene),
                ["shape"] = shape, ["name"] = name,
                ["position"] = ProBuilderMcpTools.Vec(position),
                ["scale"] = ProBuilderMcpTools.Vec(scale)
            });
        }

        internal static JToken ProposeExtrude(JObject args)
        {
            McpExtensionRegistry.RequireReviewedEditPermission();
            string summary = (string)args["summary"];
            ValidateSummary(summary);
            string targetId = (string)args["targetId"];
            ProBuilderMesh mesh = ResolveMesh(targetId, true);

            if (args["faceIndex"] == null || args["faceIndex"].Type != JTokenType.Integer)
                throw new ArgumentException("faceIndex must be a zero-based integer.");
            int faceIndex = args["faceIndex"].Value<int>();
            if (faceIndex < 0 || faceIndex > 100000 || faceIndex >= mesh.faceCount)
                throw new ArgumentException("faceIndex is outside this mesh's face list.");
            JToken distanceValue = args["distance"];
            if (distanceValue == null ||
                (distanceValue.Type != JTokenType.Integer && distanceValue.Type != JTokenType.Float))
                throw new ArgumentException("distance must be numeric.");
            float distance = distanceValue.Value<float>();
            if (float.IsNaN(distance) || float.IsInfinity(distance) ||
                Mathf.Abs(distance) < 0.0001f || Mathf.Abs(distance) > 10f)
                throw new ArgumentException("distance must be nonzero and within -10 to 10.");

            Scene scene = CheckedScene(mesh.gameObject.scene.path);
            return Enqueue(new JObject
            {
                ["kind"] = "extrude", ["summary"] = summary,
                ["scenePath"] = scene.path, ["sceneSha256"] = HashScene(scene),
                ["targetId"] = targetId, ["faceIndex"] = faceIndex, ["distance"] = distance,
                ["expectedVertexCount"] = mesh.vertexCount, ["expectedFaceCount"] = mesh.faceCount
            });
        }

        internal static JToken ProposeGeometry(string action, JObject args)
        {
            McpExtensionRegistry.RequireReviewedEditPermission();
            string summary = (string)args["summary"];
            ValidateSummary(summary);
            string targetId = (string)args["targetId"];
            if (string.IsNullOrWhiteSpace(targetId)) throw new ArgumentException("Saved targetId required.");
            GameObject go = ProBuilderGeometryTools.ResolveSource(targetId);
            if (EditorUtility.IsPersistent(go) || PrefabUtility.IsPartOfPrefabInstance(go) ||
                (go.hideFlags & HideFlags.NotEditable) != 0)
                throw new InvalidOperationException("Target must be an editable non-prefab scene object.");
            Scene scene = CheckedScene(go.scene.path);
            ProBuilderGeometryTools.Validate(action, go, args);
            return Enqueue(new JObject {
                ["kind"] = "geometry", ["action"] = action, ["summary"] = summary,
                ["targetId"] = targetId, ["targetName"] = go.name,
                ["scenePath"] = scene.path, ["sceneSha256"] = HashScene(scene),
                ["arguments"] = args.DeepClone()
            });
        }

        // A single locally approved, atomic transaction of 2-3 existing geometry actions.
        // Each step uses the same target; indices are evaluated sequentially and must
        // remain valid after earlier topology edits. All steps share one Unity Undo group.
        internal static JToken ProposeGeometryBatch(JObject args)
        {
            McpExtensionRegistry.RequireReviewedEditPermission();
            string summary = (string)args["summary"];
            ValidateSummary(summary);
            string targetId = (string)args["targetId"];
            if (string.IsNullOrWhiteSpace(targetId))
                throw new ArgumentException("Saved targetId required for batch edits.");
            GameObject go = ProBuilderGeometryTools.ResolveSource(targetId);
            if (EditorUtility.IsPersistent(go) || PrefabUtility.IsPartOfPrefabInstance(go) ||
                (go.hideFlags & HideFlags.NotEditable) != 0)
                throw new InvalidOperationException("Batch target must be an editable non-prefab scene object.");
            Scene scene = CheckedScene(go.scene.path);
            ProBuilderMesh mesh = go.GetComponent<ProBuilderMesh>();
            if (mesh == null)
                throw new InvalidOperationException("Batch edits require an existing ProBuilderMesh.");
            JArray steps = args["steps"] as JArray;
            if (steps == null || steps.Count < 2 || steps.Count > 3)
                throw new ArgumentException("Batch requires 2 or 3 sequential geometry steps.");

            var validatedSteps = new JArray();
            foreach (JToken token in steps)
            {
                JObject step = token as JObject;
                if (step == null || step.Properties().Any(p => p.Name != "action" && p.Name != "arguments"))
                    throw new ArgumentException("Each step needs only action and arguments.");
                string action = (string)step["action"];
                if (!BatchActions.Contains(action))
                    throw new ArgumentException("Unsupported batch action: " + action);
                JObject stepArgs = step["arguments"] as JObject;
                if (stepArgs == null || stepArgs.Property("targetId") != null || stepArgs.Property("summary") != null)
                    throw new ArgumentException("Step arguments cannot override batch targetId or summary.");
                ProBuilderGeometryTools.Validate(action, go, BuildStepArgs(targetId, summary, stepArgs));
                validatedSteps.Add(new JObject { ["action"] = action, ["arguments"] = stepArgs.DeepClone() });
            }

            return Enqueue(new JObject {
                ["kind"] = "batch", ["action"] = "batch_geometry", ["summary"] = summary,
                ["targetId"] = targetId, ["targetName"] = go.name,
                ["scenePath"] = scene.path, ["sceneSha256"] = HashScene(scene),
                ["expectedVertexCount"] = mesh.vertexCount, ["expectedFaceCount"] = mesh.faceCount,
                ["steps"] = validatedSteps
            });
        }

        private static readonly string[] BatchActions = {
            "move_vertices", "delete_faces", "delete_vertices", "extrude_faces",
            "extrude_edges", "bevel_edges", "connect_faces", "connect_edges",
            "triangulate_faces", "merge_faces", "weld_vertices", "merge_vertices",
            "split_vertices", "set_material", "set_face_color", "set_smoothing",
            "conform_normals", "flip_normals", "center_pivot", "set_pivot",
            "freeze_scale", "refresh_mesh", "repair_mesh"
        };

        private static JObject BuildStepArgs(string targetId, string summary, JObject stepArguments)
        {
            var result = new JObject { ["targetId"] = targetId, ["summary"] = summary };
            foreach (JProperty prop in stepArguments.Properties())
                result[prop.Name] = prop.Value.DeepClone();
            return result;
        }

        internal static JArray List(bool includeCompleted)
        {
            var result = new JArray();
            foreach (JObject record in Records.OfType<JObject>().Reverse())
            {
                if (!includeCompleted && (string)record["status"] != "Pending" &&
                    (string)record["status"] != "RecoveryRequired") continue;
                result.Add(new JObject
                {
                    ["id"] = record["id"], ["kind"] = record["kind"],
                    ["status"] = record["status"], ["summary"] = record["summary"],
                    ["scenePath"] = record["scenePath"], ["createdUtc"] = record["createdUtc"],
                    ["message"] = record["message"], ["action"] = record["action"],
                    ["failedStep"] = record["failedStep"], ["rollbackStatus"] = record["rollbackStatus"],
                    ["details"] = record["steps"] ?? record["arguments"] ?? new JObject { ["shape"] = record["shape"], ["name"] = record["name"], ["targetId"] = record["targetId"], ["faceIndex"] = record["faceIndex"], ["distance"] = record["distance"], ["position"] = record["position"], ["scale"] = record["scale"] }
                });
                if (result.Count >= 60) break;
            }
            return result;
        }

        internal static void Reject(string id)
        {
            JObject record = Find(id);
            string status = (string)record["status"];
            if (status != "Pending" && status != "RecoveryRequired")
                throw new InvalidOperationException("Only Pending or RecoveryRequired proposals can be rejected locally.");
            string previousMessage = (string)record["message"];
            record["status"] = "Rejected";
            record["message"] = status == "RecoveryRequired"
                ? "Recovery closed locally after inspecting the scene/Undo. Previous failure: " + (previousMessage ?? "Unspecified.")
                : "Rejected locally in Unity.";
            Save();
        }

        private static JObject Find(string id)
        {
            JObject record = Records.OfType<JObject>().FirstOrDefault(r => (string)r["id"] == id);
            if (record == null) throw new ArgumentException("Unknown ProBuilder proposal: " + id);
            return record;
        }

        internal static void Approve(string id)
        {
            JObject record = Find(id);
            if ((string)record["status"] != "Pending")
                throw new InvalidOperationException("Proposal is not pending.");
            McpExtensionRegistry.RequireReviewedEditPermission();

            Scene scene = CheckedScene((string)record["scenePath"]);
            if (HashScene(scene) != (string)record["sceneSha256"])
                throw new InvalidOperationException("Scene file changed since the proposal; reject and propose again.");

            ProBuilderMesh mesh = null;
            if ((string)record["kind"] == "extrude")
            {
                mesh = ResolveMesh((string)record["targetId"], true);
                if (mesh.gameObject.scene.path != scene.path ||
                    mesh.vertexCount != record["expectedVertexCount"].Value<int>() ||
                    mesh.faceCount != record["expectedFaceCount"].Value<int>())
                    throw new InvalidOperationException("ProBuilder target mesh or scene has changed; reject and propose again.");
                int index = record["faceIndex"].Value<int>();
                if (index < 0 || index >= mesh.faceCount)
                    throw new InvalidOperationException("Face index is no longer valid.");
            }

            GameObject geometryTarget = null;
            if ((string)record["kind"] == "geometry")
            {
                geometryTarget = ProBuilderGeometryTools.ResolveSource((string)record["targetId"]);
                if (geometryTarget.scene.path != scene.path || EditorUtility.IsPersistent(geometryTarget) || PrefabUtility.IsPartOfPrefabInstance(geometryTarget) || (geometryTarget.hideFlags & HideFlags.NotEditable) != 0)
                    throw new InvalidOperationException("Geometry target is no longer editable.");
                ProBuilderGeometryTools.Validate((string)record["action"], geometryTarget, (JObject)record["arguments"]);
            }
            if ((string)record["kind"] == "contour" ||
                (string)record["kind"] == "curved_helmet")
            {
                ProBuilderContourTools.Validate((JObject)record["arguments"]);
                var source = ProBuilderContourTools.GetReference(record);
                if (source.scene.path != scene.path)
                    throw new InvalidOperationException("Contour reference moved to another scene.");
            }
            GameObject batchTarget = null;
            if ((string)record["kind"] == "batch")
            {
                batchTarget = ProBuilderGeometryTools.ResolveSource((string)record["targetId"]);
                if (batchTarget.scene.path != scene.path || EditorUtility.IsPersistent(batchTarget) ||
                    PrefabUtility.IsPartOfPrefabInstance(batchTarget) ||
                    (batchTarget.hideFlags & HideFlags.NotEditable) != 0)
                    throw new InvalidOperationException("Batch target is no longer editable.");
                ProBuilderMesh currentMesh = batchTarget.GetComponent<ProBuilderMesh>();
                if (currentMesh == null ||
                    currentMesh.vertexCount != record["expectedVertexCount"].Value<int>() ||
                    currentMesh.faceCount != record["expectedFaceCount"].Value<int>())
                    throw new InvalidOperationException("Batch target topology changed; reject and repropose.");
                JArray steps = record["steps"] as JArray;
                if (steps == null || steps.Count < 2 || steps.Count > 3)
                    throw new InvalidOperationException("Invalid saved batch steps.");
                foreach (JToken stepToken in steps)
                {
                    JObject step = stepToken as JObject;
                    string action = step == null ? null : (string)step["action"];
                    if (!BatchActions.Contains(action))
                        throw new InvalidOperationException("Unsupported saved batch action.");
                    // Validate each again during execution: topology indices can change
                    // between successive operations and must be checked on the live mesh.
                }
            }

            record["status"] = "Applying";
            Save();
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("MCP2UNITY ProBuilder edit");
            string failedStep = null;
            try
            {
                if ((string)record["kind"] == "create")
                {
                    ShapeType shape;
                    if (!Enum.TryParse((string)record["shape"], out shape))
                        throw new InvalidOperationException("Unsupported shape in proposal.");
                    ProBuilderMesh created = ShapeGenerator.CreateShape(shape, PivotLocation.Center);
                    GameObject go = created.gameObject;
                    Undo.RegisterCreatedObjectUndo(go, "MCP2UNITY ProBuilder create shape");
                    go.name = (string)record["name"];
                    go.transform.position = Vector(record["position"], Vector3.zero, false, "position");
                    go.transform.localScale = Vector(record["scale"], Vector3.one, true, "scale");
                    SceneManager.MoveGameObjectToScene(go, scene);
                    Selection.activeGameObject = go;
                    record["createdGlobalObjectId"] = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString();
                }
                else if ((string)record["kind"] == "contour" ||
                         (string)record["kind"] == "curved_helmet")
                {
                    ProBuilderMesh scratch = (string)record["kind"] == "curved_helmet"
                        ? ProBuilderCurvedHelmetTools.Apply(record, scene)
                        : ProBuilderContourTools.Apply(record, scene);
                    record["createdGlobalObjectId"] = GlobalObjectId.GetGlobalObjectIdSlow(scratch.gameObject).ToString();
                    record["outputVertexCount"] = scratch.vertexCount;
                    record["outputFaceCount"] = scratch.faceCount;
                    record["outputTriangleCount"] = scratch.faces.Sum(f => f.indexes.Count / 3);
                }
                else if ((string)record["kind"] == "extrude")
                {
                    Undo.RegisterCompleteObjectUndo(mesh, "MCP2UNITY ProBuilder extrude face");
                    Face face = mesh.faces[record["faceIndex"].Value<int>()];
                    Face[] extruded = mesh.Extrude(new[] { face }, ExtrudeMethod.FaceNormal, record["distance"].Value<float>());
                    if (extruded == null || extruded.Length == 0)
                        throw new InvalidOperationException("ProBuilder did not extrude this face.");
                    mesh.ToMesh();
                    mesh.Refresh();
                    EditorUtility.SetDirty(mesh);
                }
                else if ((string)record["kind"] == "geometry")
                    ProBuilderGeometryTools.Apply((string)record["action"], geometryTarget, (JObject)record["arguments"]);
                else if ((string)record["kind"] == "batch")
                {
                    string batchId = (string)record["targetId"];
                    string batchSummary = (string)record["summary"];
                    int stepNumber = 0;
                    foreach (JToken token in (JArray)record["steps"])
                    {
                        JObject step = (JObject)token;
                        string action = (string)step["action"];
                        failedStep = "Step " + (++stepNumber) + " (" + action + ")";
                        JObject stepArguments = (JObject)step["arguments"];
                        ProBuilderGeometryTools.Apply(action, batchTarget,
                            BuildStepArgs(batchId, batchSummary, stepArguments));
                    }
                }
                else
                    throw new InvalidOperationException("Unknown ProBuilder proposal kind.");

                Undo.CollapseUndoOperations(undoGroup);
                EditorSceneManager.MarkSceneDirty(scene);
                record["status"] = "Applied";
                record["message"] = "Applied locally. Use Unity Undo to revert, then save the scene.";
                Save();
            }
            catch (Exception ex)
            {
                string rollbackStatus;
                try
                {
                    Undo.RevertAllDownToGroup(undoGroup);
                    rollbackStatus = "Unity Undo rollback requested";
                }
                catch (Exception undoEx)
                {
                    rollbackStatus = "Unity Undo rollback FAILED: " + undoEx.Message;
                }
                record["status"] = "RecoveryRequired";
                record["failedStep"] = failedStep ?? ((string)record["action"] ?? (string)record["kind"]);
                record["rollbackStatus"] = rollbackStatus;
                record["message"] = record["failedStep"] + " failed: " + ex.GetType().Name +
                    ": " + ex.Message + ". " + rollbackStatus +
                    ". Inspect the saved mesh and Undo before closing recovery.";
                Save();
                Debug.LogError("[MCP2UNITY ProBuilder] " + record["message"]);
                throw;
            }
        }
    }
}
