using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.SceneManagement;
using WasimDevelopment.UnityMcpBridge;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    /// <summary>
    /// Builds a NEW ProBuilder polygonal mesh from author-drawn normalized contours,
    /// with real interior holes. The source mesh is read for bounds only:
    /// no source positions, triangles, mesh assets, components or materials are copied.
    /// </summary>
    internal static class ProBuilderContourTools
    {
        internal static void Register()
        {
            var point = new JObject {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = new JObject {
                    ["x"] = new JObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 },
                    ["y"] = new JObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 }
                },
                ["required"] = new JArray("x", "y")
            };
            var points = new JObject {
                ["type"] = "array", ["minItems"] = 3, ["maxItems"] = 96,
                ["items"] = point.DeepClone()
            };
            var schema = new JObject {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["properties"] = new JObject {
                    ["sourceId"] = new JObject { ["type"] = "string", ["description"] = "Read-only GlobalObjectId of the reference MeshFilter GameObject (NEVER edited or converted)." },
                    ["name"] = new JObject { ["type"] = "string", ["description"] = "Name of a NEW ProBuilder GameObject." },
                    ["outline"] = points,
                    ["holes"] = new JObject { ["type"] = "array", ["maxItems"] = 8, ["items"] = points.DeepClone() },
                    ["depthRatio"] = new JObject { ["type"] = "number", ["minimum"] = 0.005, ["maximum"] = 0.5, ["description"] = "New extrusion thickness as a fraction of source local width." },
                    ["offsetWidth"] = new JObject { ["type"] = "number", ["minimum"] = 1, ["maximum"] = 5, ["description"] = "Place the NEW object this many reference widths to the right for side-by-side comparison." },
                    ["summary"] = new JObject { ["type"] = "string" }
                },
                ["required"] = new JArray("sourceId", "name", "outline", "holes", "depthRatio", "offsetWidth", "summary")
            };
            McpExtensionRegistry.Register(
                "unity_ext_prob_create_contour_from_scratch",
                "Create a NEW ProBuilder mesh by manually authored normalized XY outline and holes, extruded by depthRatio. Source mesh is used ONLY for read-only bounding-box alignment; no vertices, faces, triangle data, materials, or assets are copied/converted. Local Unity approval mandatory.",
                schema, ProBuilderProposalStore.ProposeContour,
                readOnly: false, destructive: false, idempotent: false);
        }

        private static Vector2 Point(JToken token)
        {
            var obj = token as JObject;
            if (obj == null || obj.Properties().Any(p => p.Name != "x" && p.Name != "y"))
                throw new ArgumentException("A contour point must contain only numeric x,y.");
            var x = obj["x"];
            var y = obj["y"];
            if (x == null || y == null ||
                (x.Type != JTokenType.Float && x.Type != JTokenType.Integer) ||
                (y.Type != JTokenType.Float && y.Type != JTokenType.Integer))
                throw new ArgumentException("Contour point coordinates must be numeric.");
            float vx = x.Value<float>(), vy = y.Value<float>();
            if (float.IsNaN(vx) || float.IsNaN(vy) || float.IsInfinity(vx) || float.IsInfinity(vy) ||
                vx < 0 || vx > 1 || vy < 0 || vy > 1)
                throw new ArgumentException("Contour points must be normalized between 0 and 1.");
            return new Vector2(vx, vy);
        }

        private static List<Vector2> ReadPoints(JToken token, int max)
        {
            var arr = token as JArray;
            if (arr == null || arr.Count < 3 || arr.Count > max)
                throw new ArgumentException("Each polygon requires between 3 and " + max + " points.");
            var points = arr.Select(Point).ToList();
            if (Mathf.Abs(SignedArea(points)) < 0.000001f)
                throw new ArgumentException("A polygon has zero area.");
            return points;
        }

        private static float SignedArea(IList<Vector2> pts)
        {
            float area = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % pts.Count];
                area += a.x * b.y - b.x * a.y;
            }
            return area * 0.5f;
        }

        private static bool Contains(IList<Vector2> polygon, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[i], b = polygon[j];
                if (((a.y > p.y) != (b.y > p.y)) &&
                    p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        internal static void Validate(JObject args)
        {
            string name = (string)args["name"];
            string summary = (string)args["summary"];
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || name.Contains("/") || name.Contains("\\"))
                throw new ArgumentException("Give the NEW object a valid name (1-100 characters).");
            if (string.IsNullOrWhiteSpace(summary) || summary.Length > 500)
                throw new ArgumentException("Summary must contain 1-500 characters.");
            if (string.IsNullOrWhiteSpace((string)args["sourceId"]))
                throw new ArgumentException("Saved source GlobalObjectId is required.");
            var outer = ReadPoints(args["outline"], 96);
            var holes = args["holes"] as JArray;
            if (holes == null || holes.Count > 8)
                throw new ArgumentException("Provide an array of up to 8 holes.");
            foreach (JToken hole in holes)
            {
                var inner = ReadPoints(hole, 96);
                // Every hole must remain inside the outer silhouette.
                if (!inner.All(p => Contains(outer, p)))
                    throw new ArgumentException("One or more hole vertices lie outside the outer silhouette.");
            }
            float depth = (float?)args["depthRatio"] ?? -1;
            float offset = (float?)args["offsetWidth"] ?? -1;
            if (float.IsNaN(depth) || float.IsInfinity(depth) || depth < 0.005f || depth > 0.5f)
                throw new ArgumentException("depthRatio must be 0.005-0.5.");
            if (float.IsNaN(offset) || float.IsInfinity(offset) || offset < 1 || offset > 5)
                throw new ArgumentException("offsetWidth must be 1-5.");
        }

        internal static GameObject GetReference(JObject record)
        {
            string sourceId = (string)record["sourceId"];
            if (!GlobalObjectId.TryParse(sourceId, out GlobalObjectId id))
                throw new ArgumentException("sourceId must be a saved-scene GlobalObjectId.");
            var go = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as GameObject;
            if (go == null)
                throw new InvalidOperationException("Reference GameObject no longer exists.");
            var filter = go.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                throw new InvalidOperationException("Reference GameObject needs an existing MeshFilter, read-only.");
            if (go.GetComponent<MeshRenderer>() == null)
                throw new InvalidOperationException("Reference GameObject requires a MeshRenderer.");
            var size = filter.sharedMesh.bounds.size;
            if (size.x < 0.0001f || size.y < 0.0001f)
                throw new InvalidOperationException("Reference XY bounds are too small for a profile.");
            return go;
        }

        internal static ProBuilderMesh Apply(JObject record, Scene scene)
        {
            Validate((JObject)record["arguments"]);
            var source = GetReference(record);
            if (source.scene.path != scene.path)
                throw new InvalidOperationException("Reference source moved to another scene.");
            Bounds sourceBounds = source.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 dimensions = sourceBounds.size;
            var args = (JObject)record["arguments"];
            float depth = (float)args["depthRatio"] * dimensions.x;
            float offset = (float)args["offsetWidth"] * dimensions.x;
            Func<JToken, List<Vector3>> toPositions = token =>
                ReadPoints(token, 96).Select(p =>
                    new Vector3((p.x - 0.5f) * dimensions.x, (p.y - 0.5f) * dimensions.y, 0)).ToList();
            var outline = toPositions(args["outline"]);
            var holes = new List<IList<Vector3>>();
            foreach (JToken h in (JArray)args["holes"]) holes.Add(toPositions(h));

            ProBuilderMesh created = ProBuilderMesh.Create();
            GameObject go = created.gameObject;
            Undo.RegisterCreatedObjectUndo(go, "MCP2UNITY ProBuilder scratch silhouette");
            go.name = (string)record["name"];
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.rotation = source.transform.rotation;
            go.transform.localScale = source.transform.lossyScale;
            go.transform.position = source.transform.TransformPoint(sourceBounds.center) +
                                    source.transform.right * offset;
            ActionResult result = created.CreateShapeFromPolygon(outline, depth, false, holes);
            if (result == null || result.status != ActionResult.Status.Success)
                throw new InvalidOperationException("ProBuilder silhouette triangulation failed: " +
                    (result == null ? "null" : result.notification));
            if (created.faceCount < 2 || created.vertexCount < 6)
                throw new InvalidOperationException("ProBuilder polygon output was empty or invalid.");
            EditorUtility.SetDirty(created);
            Selection.activeGameObject = go;
            return created;
        }
    }
}
