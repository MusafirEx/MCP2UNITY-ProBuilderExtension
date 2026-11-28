using System;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using WasimDevelopment.UnityMcpBridge;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    /// <summary>
    /// Editor-only MCP tool declarations. Geometry changes are *proposals*, never immediate writes.
    /// </summary>
    [InitializeOnLoad]
    internal static class ProBuilderMcpTools
    {
        static ProBuilderMcpTools()
        {
            McpExtensionRegistry.Register(
                "unity_ext_prob_inspect_mesh",
                "Inspect selected or GlobalObjectId-targeted Unity ProBuilder mesh, including its bounded face index list.",
                Schema(P("targetId", Str("Optional saved-scene GlobalObjectId; otherwise selected GameObject.")),
                       P("maximumFaces", Int("Maximum face records (1-64).", 32, 1, 64))),
                Inspect);

            McpExtensionRegistry.Register(
                "unity_ext_prob_create_shape",
                "Queue a ProBuilder primitive for local review in Window > MCP2UNITY > ProBuilder Reviews. Requires a clean saved active scene. scale is Transform.localScale.",
                Required(Schema(P("shape", Allowed("Cube", "Cylinder", "Plane", "Sphere", "Stair", "Prism", "CurvedStair", "Door", "Pipe", "Cone", "Sprite", "Arch", "Torus")),
                                P("name", Str("New GameObject name, 1-100 characters.")),
                                P("position", Vector("World-space position.")),
                                P("scale", Vector("Positive localScale factors; not world dimensions.")),
                                P("summary", Str("Why this shape should be created (1-500 characters)."))),
                         "shape", "name", "summary"),
                ProBuilderProposalStore.ProposeCreate, readOnly: false, idempotent: false);

            McpExtensionRegistry.Register(
                "unity_ext_prob_extrude_face",
                "Queue extrusion of one bounded ProBuilder face index for local Unity approval. Requires globalObjectId from inspect_mesh.",
                Required(Schema(P("targetId", Str("GlobalObjectId of a saved-scene ProBuilder GameObject.")),
                                P("faceIndex", Int("Zero-based ProBuilder face index (0-100000).", 0, 0, 100000)),
                                P("distance", Num("Signed extrusion distance in meters, abs <= 10; nonzero.")),
                                P("summary", Str("Why this face should be extruded (1-500 characters)."))),
                         "targetId", "faceIndex", "distance", "summary"),
                ProBuilderProposalStore.ProposeExtrude, readOnly: false, idempotent: false);

            McpExtensionRegistry.Register(
                "unity_ext_prob_get_proposals",
                "List pending and (optionally) completed ProBuilder extension proposals. Apply/reject is local-only.",
                Schema(P("includeCompleted", new JObject { ["type"] = "boolean", ["default"] = false })),
                a => ProBuilderProposalStore.List(a["includeCompleted"]?.Value<bool>() ?? false));
            McpExtensionRegistry.Register(
                "unity_ext_prob_batch_geometry",
                "Queue 2-3 ProBuilder geometry edits on the same saved-scene mesh as ONE locally reviewed, atomic Undo transaction. Steps run in order; indices may change after topology edits. Save scene after approval.",
                Required(Schema(
                    P("targetId", Str("GlobalObjectId of an editable saved-scene ProBuilder GameObject.")),
                    P("summary", Str("Why the 2-3 step batch is needed (1-500 characters).")),
                    P("steps", new JObject {
                        ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 3,
                        ["items"] = Required(Schema(
                            P("action", Allowed("move_vertices", "delete_faces", "delete_vertices",
                                "extrude_faces", "extrude_edges", "bevel_edges", "connect_faces", "connect_edges",
                                "triangulate_faces", "merge_faces", "weld_vertices", "merge_vertices",
                                "split_vertices", "set_material", "set_face_color", "set_smoothing",
                                "conform_normals", "flip_normals", "center_pivot", "set_pivot",
                                "freeze_scale", "refresh_mesh", "repair_mesh")),
                            P("arguments", new JObject { ["type"] = "object",
                                ["description"] = "Action-specific fields such as faceIndices, vertexIndices, edges, color, group, amount or distance.",
                                ["additionalProperties"] = true })
                        ), "action", "arguments")
                    })
                ), "targetId", "summary", "steps"),
                ProBuilderProposalStore.ProposeGeometryBatch,
                readOnly: false, destructive: true, idempotent: false);

            ProBuilderGeometryTools.Register();
            ProBuilderContourTools.Register();
        }

        private static JToken Inspect(JObject args)
        {
            string targetId = args["targetId"]?.Value<string>();
            int maximumFaces = System.Math.Max(1, System.Math.Min(64, args["maximumFaces"]?.Value<int>() ?? 32));
            ProBuilderMesh mesh = ProBuilderProposalStore.ResolveMesh(targetId, false);
            GameObject go = mesh.gameObject;

            // Count all faces, not just the bounded preview below.
            // ProBuilder faces are editable polygons, including quads and N-gons;
            // Unity renders them as triangles.
            long triangleCount = 0;
            int triangularFaces = 0, quadFaces = 0, ngonFaces = 0;
            foreach (Face face in mesh.faces)
            {
                int indexCount = face.indexes.Count;
                triangleCount += indexCount / 3;
                if (indexCount == 3) triangularFaces++;
                else if (indexCount == 6 && face.distinctIndexes.Count == 4) quadFaces++;
                else if (indexCount > 6) ngonFaces++;
            }

            JArray faces = new JArray();
            for (int i = 0; i < System.Math.Min(mesh.faceCount, maximumFaces); i++)
            {
                Face face = mesh.faces[i];
                faces.Add(new JObject
                {
                    ["index"] = i,
                    ["triangleIndexCount"] = face.indexes.Count,
                    ["submeshIndex"] = face.submeshIndex,
                    ["smoothingGroup"] = face.smoothingGroup
                });
            }

            JArray materials = new JArray();
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                Material[] shared = renderer.sharedMaterials;
                for (int i = 0; i < System.Math.Min(16, shared.Length); i++)
                    materials.Add(shared[i] != null ? shared[i].name : null);
            }

            MeshFilter filter = go.GetComponent<MeshFilter>();
            Bounds bounds = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds : new Bounds();
            return new JObject
            {
                ["name"] = go.name,
                ["globalObjectId"] = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString(),
                ["scenePath"] = go.scene.path,
                ["isSceneDirty"] = go.scene.isDirty,
                ["vertexCount"] = mesh.vertexCount,
                ["faceCount"] = mesh.faceCount,
                ["triangleCount"] = triangleCount,
                ["triangleFaceCount"] = triangularFaces,
                ["quadFaceCount"] = quadFaces,
                ["ngonFaceCount"] = ngonFaces,
                ["polygonNote"] = "ProBuilder quadFaceCount means editable four-vertex faces, while triangleCount is the rendered triangle total. N-gons may contain many rendered triangles.",
                ["position"] = Vec(go.transform.position),
                ["localScale"] = Vec(go.transform.localScale),
                ["localMeshBoundsCenter"] = Vec(bounds.center),
                ["localMeshBoundsSize"] = Vec(bounds.size),
                ["materials"] = materials,
                ["faces"] = faces,
                ["facesTruncated"] = mesh.faceCount > maximumFaces
            };
        }

        internal static JObject Vec(Vector3 vector)
        {
            return new JObject { ["x"] = vector.x, ["y"] = vector.y, ["z"] = vector.z };
        }

        private static JObject Schema(params JProperty[] props)
        {
            JObject properties = new JObject();
            foreach (JProperty property in props) properties.Add(property);
            return new JObject { ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false };
        }

        private static JObject Required(JObject schema, params string[] props)
        {
            schema["required"] = new JArray(props);
            return schema;
        }

        private static JProperty P(string name, JObject type) => new JProperty(name, type);
        private static JObject Str(string desc) => new JObject { ["type"] = "string", ["description"] = desc };
        private static JObject Num(string desc) => new JObject { ["type"] = "number", ["description"] = desc };
        private static JObject Int(string desc, int def, int min, int max) =>
            new JObject { ["type"] = "integer", ["description"] = desc, ["default"] = def, ["minimum"] = min, ["maximum"] = max };
        private static JObject Vector(string desc) =>
            Required(new JObject { ["type"] = "object", ["description"] = desc, ["additionalProperties"] = false,
                ["properties"] = new JObject
                {
                    ["x"] = new JObject { ["type"] = "number" },
                    ["y"] = new JObject { ["type"] = "number" },
                    ["z"] = new JObject { ["type"] = "number" }
                } }, "x", "y", "z");

        private static JObject Allowed(params string[] values) =>
            new JObject { ["type"] = "string", ["enum"] = new JArray(values) };
    }
}
