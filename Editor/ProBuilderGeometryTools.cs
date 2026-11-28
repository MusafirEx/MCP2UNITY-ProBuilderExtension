using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using WasimDevelopment.UnityMcpBridge;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    internal static class ProBuilderGeometryTools
    {
        private static JObject StringField() => new JObject { ["type"]="string" };
        private static JObject NumberField() => new JObject { ["type"]="number" };
        private static JObject IndexField() => new JObject { ["type"]="integer", ["minimum"]=0 };
        private static JObject Indices() => new JObject { ["type"]="array", ["items"]=IndexField(), ["minItems"]=1, ["maxItems"]=256 };
        private static JObject VectorField(params string[] fields) => new JObject {
            ["type"]="object", ["properties"]=new JObject(fields.Select(f=>new JProperty(f,NumberField()))),
            ["required"]=new JArray(fields), ["additionalProperties"]=false };
        private static JObject Schema(JObject props, params string[] required) => new JObject {
            ["type"]="object", ["properties"]=props, ["required"]=new JArray(required), ["additionalProperties"]=false };
        private static JObject EdgeField() => new JObject {
            ["type"]="object", ["properties"]=new JObject { ["a"]=IndexField(), ["b"]=IndexField() },
            ["required"]=new JArray("a","b"), ["additionalProperties"]=false };
        private static JObject EdgesField() => new JObject { ["type"]="array", ["items"]=EdgeField(), ["minItems"]=1, ["maxItems"]=128 };

        internal static void Register()
        {
            McpExtensionRegistry.Register("unity_ext_prob_inspect_geometry",
                "Inspect paginated ProBuilder vertices and faces, including local positions, face centers, normals, boundary edges and vertex indexes. Indices are zero-based and change after topology edits.",
                Schema(new JObject { ["targetId"]=StringField(), ["vertexStart"]=IndexField(), ["faceStart"]=IndexField(), ["limit"]=new JObject { ["type"]="integer",["minimum"]=1,["maximum"]=128 } }), Inspect);
            McpExtensionRegistry.Register("unity_ext_prob_inspect_source_mesh",
                "Read-only inspect selected or identified MeshFilter GameObject: saved GlobalObjectId, bounds, exact per-submesh native triangle/quad/index counts and topology. Never modifies or converts the source.",
                Schema(new JObject { ["targetId"]=StringField() }), InspectSource);
            Write("probuilderize", "Convert an ordinary readable triangle/quad MeshFilter object to ProBuilder in place, keeping its GameObject and transform.", new JObject());
            Write("move_vertices", "Translate selected vertices in mesh local coordinates; all coincident vertices move together.", new JObject { ["vertexIndices"]=Indices(), ["delta"]=VectorField("x","y","z") }, "vertexIndices","delta");
            Write("delete_faces", "Delete selected faces. Cannot delete all faces.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("delete_vertices", "Delete faces referencing selected vertices, then remove unused vertices safely. Cannot leave an empty mesh.", new JObject { ["vertexIndices"]=Indices() }, "vertexIndices");
            Write("extrude_faces", "Extrude multiple faces along face normals by a signed local-space distance.", new JObject { ["faceIndices"]=Indices(), ["distance"]=NumberField() }, "faceIndices","distance");
            Write("extrude_edges", "Extrude selected boundary edges together, without allowing manifold extrusion.", new JObject { ["edges"]=EdgesField(), ["distance"]=NumberField() }, "edges","distance");
            Write("bevel_edges", "Bevel specified mesh face edges by a positive local-space amount.", new JObject { ["edges"]=EdgesField(), ["amount"]=NumberField() }, "edges","amount");
            Write("connect_faces", "Connect or subdivide selected faces using the public ConnectElements API.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("connect_edges", "Connect selected edges using the public ConnectElements API.", new JObject { ["edges"]=EdgesField() }, "edges");
            Write("triangulate_faces", "Split selected polygon faces into triangles.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("merge_faces", "Merge adjacent selected faces into a polygon.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("weld_vertices", "Weld selected nearby vertices using a positive local-space radius.", new JObject { ["vertexIndices"]=Indices(), ["radius"]=NumberField() }, "vertexIndices","radius");
            Write("merge_vertices", "Merge selected vertices as a coincident ProBuilder shared-vertex group at their average position without leaving invalid face indices.", new JObject { ["vertexIndices"]=Indices() }, "vertexIndices");
            Write("split_vertices", "Split selected vertices from coincident groups.", new JObject { ["vertexIndices"]=Indices() }, "vertexIndices");
            Write("set_material", "Assign an existing project .mat asset to selected faces.", new JObject { ["faceIndices"]=Indices(), ["materialPath"]=StringField() }, "faceIndices","materialPath");
            Write("set_face_color", "Set selected face vertex colors (RGBA in 0-1).", new JObject { ["faceIndices"]=Indices(), ["color"]=VectorField("r","g","b","a") }, "faceIndices","color");
            Write("set_smoothing", "Assign smoothing group 0-255 to selected faces.", new JObject { ["faceIndices"]=Indices(), ["group"]=IndexField() }, "faceIndices","group");
            Write("conform_normals", "Make winding consistent across selected faces; does not guarantee outward normals.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("flip_normals", "Reverse the triangle winding of selected faces.", new JObject { ["faceIndices"]=Indices() }, "faceIndices");
            Write("center_pivot", "Center pivot on mesh bounds without moving world geometry. Requires no children.", new JObject());
            Write("set_pivot", "Set pivot to a world position without moving world geometry. Requires no children.", new JObject { ["position"]=VectorField("x","y","z") }, "position");
            Write("freeze_scale", "Bake local scale into geometry and reset scale to one. Requires no children.", new JObject());
            Write("refresh_mesh", "Rebuild and refresh the ProBuilder mesh and its derived attributes.", new JObject());
            Write("repair_mesh", "Remove degenerate triangles and unused vertices, then refresh geometry.", new JObject());
        }

        private static void Write(string action, string desc, JObject fields, params string[] required)
        {
            fields["targetId"]=StringField();
            fields["summary"]=StringField();
            var keys=required.Concat(new[]{"targetId","summary"}).ToArray();
            McpExtensionRegistry.Register("unity_ext_prob_"+action,
                desc+" Queues local approval; save the scene first.",
                Schema(fields,keys), a=>ProBuilderProposalStore.ProposeGeometry(action,a),
                readOnly:false, destructive:action.StartsWith("delete_"), idempotent:false);
        }

        internal static GameObject ResolveSource(string targetId)
        {
            GameObject go;
            if(string.IsNullOrWhiteSpace(targetId)) go=Selection.activeGameObject;
            else {
                if(!GlobalObjectId.TryParse(targetId,out GlobalObjectId id)) throw new ArgumentException("Invalid targetId.");
                go=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as GameObject;
            }
            if(go==null) throw new ArgumentException("Select or identify a GameObject.");
            return go;
        }

        internal static Mesh SourceMesh(GameObject go)
        {
            var filter=go.GetComponent<MeshFilter>();
            var mesh=filter==null?null:filter.sharedMesh;
            if(mesh==null || go.GetComponent<MeshRenderer>()==null) throw new ArgumentException("Requires MeshFilter and MeshRenderer.");
            return mesh;
        }

        private static JToken InspectSource(JObject a)
        {
            var go=ResolveSource((string)a["targetId"]);
            var mesh=SourceMesh(go);
            // Public Unity Mesh index counts are available even when mesh.isReadable
            // is false. These are rendered primitives, not inferred quad pairs.
            long triangles=0, nativeQuads=0;
            JArray submeshes=new JArray();
            for(int i=0;i<mesh.subMeshCount;i++){
                MeshTopology topology=mesh.GetTopology(i);
                long count=(long)mesh.GetIndexCount(i);
                long tris=topology==MeshTopology.Triangles?count/3:0;
                long quads=topology==MeshTopology.Quads?count/4:0;
                triangles+=tris; nativeQuads+=quads;
                submeshes.Add(new JObject {
                    ["index"]=i, ["topology"]=topology.ToString(),
                    ["indexCount"]=count,
                    ["triangleCount"]=tris, ["nativeQuadCount"]=quads,
                    ["triangulatedEquivalent"]=tris+quads*2
                });
            }
            return new JObject {
                ["name"]=go.name, ["globalObjectId"]=GlobalObjectId.GetGlobalObjectIdSlow(go).ToString(),
                ["scenePath"]=go.scene.path, ["isProBuilder"]=go.GetComponent<ProBuilderMesh>()!=null,
                ["readable"]=mesh.isReadable, ["vertexCount"]=mesh.vertexCount,
                ["triangleCount"]=triangles, ["nativeQuadCount"]=nativeQuads,
                ["triangulatedEquivalentCount"]=triangles+nativeQuads*2,
                ["topologyNote"]="NativeQuadCount counts only MeshTopology.Quads. Unity triangle meshes can still have quad-like adjacent triangle pairs; this inspector does not guess original modeling polygons.",
                ["localBoundsCenter"]=ProBuilderMcpTools.Vec(mesh.bounds.center),
                ["localBoundsSize"]=ProBuilderMcpTools.Vec(mesh.bounds.size),
                ["worldPosition"]=ProBuilderMcpTools.Vec(go.transform.position),
                ["worldScale"]=ProBuilderMcpTools.Vec(go.transform.lossyScale),
                ["submeshCount"]=mesh.subMeshCount, ["submeshPrimitiveCounts"]=submeshes,
                ["topologies"]=new JArray(Enumerable.Range(0,mesh.subMeshCount).Take(64).Select(i=>mesh.GetTopology(i).ToString()))
            };
        }

        private static JToken Inspect(JObject a)
        {
            var mesh=ProBuilderProposalStore.ResolveMesh((string)a["targetId"],false);
            int limit=System.Math.Max(1,System.Math.Min(128,(int?)a["limit"]??32));
            int vs=System.Math.Max(0,(int?)a["vertexStart"]??0), fs=System.Math.Max(0,(int?)a["faceStart"]??0);
            var positions=mesh.positions;
            var vertices=new JArray(); var faces=new JArray();
            for(int i=vs;i<mesh.vertexCount && i-vs<limit;i++)
                vertices.Add(new JObject { ["index"]=i, ["localPosition"]=ProBuilderMcpTools.Vec(positions[i]) });
            for(int i=fs;i<mesh.faceCount && i-fs<limit;i++){
                var f=mesh.faces[i]; var ids=f.distinctIndexes;
                Vector3 center=Vector3.zero, normal=Vector3.zero;
                foreach(int ix in ids) center+=positions[ix];
                if(ids.Count>0) center/=ids.Count;
                for(int t=0;t+2<f.indexes.Count;t+=3)
                    normal+=Vector3.Cross(positions[f.indexes[t+1]]-positions[f.indexes[t]],positions[f.indexes[t+2]]-positions[f.indexes[t]]);
                faces.Add(new JObject { ["index"]=i, ["center"]=ProBuilderMcpTools.Vec(center), ["normal"]=ProBuilderMcpTools.Vec(normal.normalized),
                    ["vertexIndices"]=new JArray(ids.Take(128)), ["edges"]=new JArray(f.edges.Take(128).Select(e=>new JObject{["a"]=e.a,["b"]=e.b})),
                    ["indicesTruncated"]=ids.Count>128 || f.edges.Count>128,
                    ["submeshIndex"]=f.submeshIndex, ["smoothingGroup"]=f.smoothingGroup });
            }
            return new JObject { ["globalObjectId"]=GlobalObjectId.GetGlobalObjectIdSlow(mesh.gameObject).ToString(),
                ["vertexCount"]=mesh.vertexCount, ["faceCount"]=mesh.faceCount, ["vertices"]=vertices, ["faces"]=faces,
                ["hasDegenerateTriangles"]=mesh.ContainsDegenerateTriangles() };
        }

        private static int[] ReadIndices(JObject a,string key,int count,int min=1)
        {
            var array=a[key] as JArray;
            if(array==null || array.Count<min || array.Count>256 || array.Any(v=>v.Type!=JTokenType.Integer))
                throw new ArgumentException(key+" requires "+min+"-256 integer indices.");
            int[] ids=array.Select(v=>v.Value<int>()).ToArray();
            if(ids.Distinct().Count()!=ids.Length || ids.Any(i=>i<0||i>=count)) throw new ArgumentException("Invalid or duplicate "+key+".");
            return ids;
        }

        private static Edge[] ReadEdges(JObject a,ProBuilderMesh mesh)
        {
            var array=a["edges"] as JArray;
            if(array==null || array.Count<1 || array.Count>128) throw new ArgumentException("Provide 1-128 edges.");
            var allowed=new HashSet<Edge>(mesh.faces.SelectMany(f=>f.edges));
            var result=new List<Edge>();
            foreach(var token in array){
                var e=token as JObject;
                if(e==null || e["a"]?.Type!=JTokenType.Integer || e["b"]?.Type!=JTokenType.Integer) throw new ArgumentException("Edge requires integer a,b.");
                var edge=new Edge((int)e["a"],(int)e["b"]);
                if(edge.a==edge.b || !allowed.Contains(edge) || result.Contains(edge)) throw new ArgumentException("Invalid or duplicate face edge.");
                result.Add(edge);
            }
            return result.ToArray();
        }

        private static float Number(JToken v,float min,float max)
        {
            if(v==null || (v.Type!=JTokenType.Integer && v.Type!=JTokenType.Float)) throw new ArgumentException("Expected numeric value.");
            float n=v.Value<float>();
            if(float.IsNaN(n)||float.IsInfinity(n)||n<min||n>max) throw new ArgumentException("Numeric value outside allowed range.");
            return n;
        }
        private static Vector3 Vector(JToken v) => new Vector3(Number(v?["x"],-10000,10000),Number(v?["y"],-10000,10000),Number(v?["z"],-10000,10000));
        private static Color ColorValue(JToken v) => new Color(Number(v?["r"],0,1),Number(v?["g"],0,1),Number(v?["b"],0,1),Number(v?["a"],0,1));
        private static Material MaterialValue(JObject a)
        {
            string p=(string)a["materialPath"];
            if(string.IsNullOrEmpty(p)||!p.StartsWith("Assets/",StringComparison.Ordinal)||!p.EndsWith(".mat",StringComparison.OrdinalIgnoreCase)||p.Contains(".."))
                throw new ArgumentException("Provide an existing Assets/ .mat path.");
            var material=AssetDatabase.LoadAssetAtPath<Material>(p);
            if(material==null) throw new ArgumentException("Material not found.");
            return material;
        }

        private static void ValidateFields(string action,JObject a)
        {
            string[] fields;
            switch(action){
                case "probuilderize": case "center_pivot": case "freeze_scale": case "refresh_mesh": case "repair_mesh": fields=Array.Empty<string>(); break;
                case "move_vertices": fields=new[]{"vertexIndices","delta"}; break;
                case "delete_faces": case "connect_faces": case "triangulate_faces": case "merge_faces": case "conform_normals": case "flip_normals": fields=new[]{"faceIndices"}; break;
                case "delete_vertices": case "merge_vertices": case "split_vertices": fields=new[]{"vertexIndices"}; break;
                case "extrude_faces": fields=new[]{"faceIndices","distance"}; break;
                case "extrude_edges": fields=new[]{"edges","distance"}; break;
                case "bevel_edges": fields=new[]{"edges","amount"}; break;
                case "connect_edges": fields=new[]{"edges"}; break;
                case "weld_vertices": fields=new[]{"vertexIndices","radius"}; break;
                case "set_material": fields=new[]{"faceIndices","materialPath"}; break;
                case "set_face_color": fields=new[]{"faceIndices","color"}; break;
                case "set_smoothing": fields=new[]{"faceIndices","group"}; break;
                case "set_pivot": fields=new[]{"position"}; break;
                default: throw new ArgumentException("Unknown geometry operation.");
            }
            if(fields.Any(key=>a[key]==null || a[key].Type==JTokenType.Null)) throw new ArgumentException("Missing operation input.");
            var allowed=fields.Concat(new[]{"targetId","summary"});
            if(a.Properties().Any(p=>!allowed.Contains(p.Name))) throw new ArgumentException("Unexpected operation input.");
        }

        internal static void Validate(string action,GameObject go,JObject a)
        {
            ValidateFields(action,a);
            if(action=="probuilderize"){
                var src=SourceMesh(go);
                if(go.GetComponent<ProBuilderMesh>()!=null || !src.isReadable || src.vertexCount<3) throw new ArgumentException("Requires an ordinary readable mesh.");
                ulong indexCount=0;
                for(int i=0;i<src.subMeshCount;i++){
                    var topology=src.GetTopology(i);
                    if(topology!=MeshTopology.Triangles && topology!=MeshTopology.Quads) throw new ArgumentException("Only triangles/quads supported.");
                    indexCount+=src.GetIndexCount(i);
                }
                if(indexCount>60000 || indexCount<3) throw new ArgumentException("Source mesh exceeds import geometry budget or is empty.");
                if(go.GetComponent<MeshRenderer>().sharedMaterials.Length==0) throw new ArgumentException("Source requires at least one material slot.");
                return;
            }
            var mesh=go.GetComponent<ProBuilderMesh>();
            if(mesh==null || mesh.vertexCount<3 || mesh.vertexCount>60000 || mesh.faceCount<1) throw new ArgumentException("Requires nonempty bounded ProBuilder geometry.");
            if(new[]{"center_pivot","set_pivot","freeze_scale"}.Contains(action) && go.transform.childCount>0)
                throw new ArgumentException("Pivot/scale edits require a childless object.");
            if(a["faceIndices"]!=null){
                var ids=ReadIndices(a,"faceIndices",mesh.faceCount,action=="merge_faces"?2:1);
                if(action=="delete_faces" && ids.Length==mesh.faceCount) throw new ArgumentException("Cannot delete all faces.");
            }
            if(a["vertexIndices"]!=null){
                var ids=ReadIndices(a,"vertexIndices",mesh.vertexCount,action=="merge_vertices"||action=="weld_vertices"?2:1);
                if(action=="delete_vertices")
                {
                    var selected = new HashSet<int>(ids);
                    int affectedFaceCount = mesh.faces.Count(f => f.indexes.Any(selected.Contains));
                    if(affectedFaceCount >= mesh.faceCount)
                        throw new ArgumentException("Deleting the selected vertices would remove all faces.");
                }
            }
            if(a["edges"]!=null) ReadEdges(a,mesh);
            if(action=="move_vertices") Vector(a["delta"]);
            if(action=="set_pivot") Vector(a["position"]);
            if(action=="extrude_faces"||action=="extrude_edges"){
                if(Mathf.Abs(Number(a["distance"],-10,10))<0.0001f) throw new ArgumentException("Distance must be nonzero.");
            }
            if(action=="bevel_edges") Number(a["amount"],0.0001f,10);
            if(action=="weld_vertices") Number(a["radius"],0.0001f,10);
            if(action=="set_material") MaterialValue(a);
            if(action=="set_face_color") ColorValue(a["color"]);
            if(action=="set_smoothing" && (a["group"]?.Type!=JTokenType.Integer || (int)a["group"]<0 || (int)a["group"]>255)) throw new ArgumentException("Group must be 0-255.");
        }

        // Unity ProBuilder's DeleteVertices does not retriangulate faces: never delete
        // a referenced vertex directly. Verify face topology before rebuilding Mesh.
        private static void EnsureValidTriangleIndices(ProBuilderMesh mesh, string action)
        {
            int count = mesh.vertexCount;
            int index = 0;
            foreach (Face face in mesh.faces)
            {
                var triangles = face.indexes;
                if (triangles == null || triangles.Count < 3 || triangles.Count % 3 != 0 ||
                    triangles.Any(i => i < 0 || i >= count))
                    throw new InvalidOperationException(
                        "Operation " + action + " left invalid triangle indices in face " + index +
                        " (vertex count " + count + "). Changes will be rolled back.");
                index++;
            }
        }

        internal static void Apply(string action,GameObject go,JObject a)
        {
            Validate(action,go,a);
            var mesh=go.GetComponent<ProBuilderMesh>();
            var renderer=go.GetComponent<MeshRenderer>();
            var filter=go.GetComponent<MeshFilter>();
            var collider=go.GetComponent<MeshCollider>();
            Undo.RegisterCompleteObjectUndo(go.transform,"ProBuilder geometry");
            if(renderer!=null) Undo.RegisterCompleteObjectUndo(renderer,"ProBuilder geometry");
            if(filter!=null) Undo.RegisterCompleteObjectUndo(filter,"ProBuilder geometry");
            if(collider!=null) Undo.RegisterCompleteObjectUndo(collider,"ProBuilder geometry");
            if(action=="probuilderize"){
                var source=SourceMesh(go);
                var materials=renderer.sharedMaterials;
                mesh=Undo.AddComponent<ProBuilderMesh>(go);
                new MeshImporter(source,materials,mesh).Import();
            } else {
                Undo.RegisterCompleteObjectUndo(mesh,"ProBuilder geometry");
                if(filter!=null && filter.sharedMesh!=null && !EditorUtility.IsPersistent(filter.sharedMesh))
                    Undo.RegisterCompleteObjectUndo(filter.sharedMesh,"ProBuilder geometry");
                else if(filter!=null && filter.sharedMesh!=null && EditorUtility.IsPersistent(filter.sharedMesh))
                    throw new InvalidOperationException("Persistent mesh assets are protected. Make a scene-owned editable mesh first.");
                Face[] faces=a["faceIndices"]==null?null:ReadIndices(a,"faceIndices",mesh.faceCount).Select(i=>mesh.faces[i]).ToArray();
                int[] vertices=a["vertexIndices"]==null?null:ReadIndices(a,"vertexIndices",mesh.vertexCount);
                Edge[] edges=a["edges"]==null?null:ReadEdges(a,mesh);
                switch(action){
                    case "move_vertices":
                        var positions=mesh.positions.ToArray();
                        Vector3 delta=Vector(a["delta"]);
                        foreach(int i in mesh.GetCoincidentVertices(vertices).Distinct()) positions[i]+=delta;
                        mesh.positions=positions; break;
                    case "delete_faces": mesh.DeleteFaces(faces); break;
                    case "delete_vertices":
                        // DeleteFaces correctly removes the referenced triangles and
                        // remaps vertex indices. DeleteVertices alone does not.
                        var selectedVertices = new HashSet<int>(vertices);
                        var affectedFaces = mesh.faces.Where(f => f.indexes.Any(selectedVertices.Contains)).ToArray();
                        if(affectedFaces.Length >= mesh.faceCount)
                            throw new InvalidOperationException("Cannot delete every face through vertex deletion.");
                        if(affectedFaces.Length > 0) mesh.DeleteFaces(affectedFaces);
                        MeshValidation.RemoveUnusedVertices(mesh);
                        break;
                    case "extrude_faces": if(mesh.Extrude(faces,ExtrudeMethod.FaceNormal,(float)a["distance"])?.Length>0) break; throw new InvalidOperationException("Face extrusion failed.");
                    case "extrude_edges": if(mesh.Extrude(edges,(float)a["distance"],true,false)?.Length>0) break; throw new InvalidOperationException("Edge extrusion failed.");
                    case "bevel_edges": if(Bevel.BevelEdges(mesh,edges,(float)a["amount"])?.Count>0) break; throw new InvalidOperationException("Bevel failed.");
                    case "connect_faces": if(mesh.Connect(faces)?.Length>0) break; throw new InvalidOperationException("Connect failed.");
                    case "connect_edges": mesh.Connect(edges); break;
                    case "triangulate_faces": mesh.ToTriangles(faces); break;
                    case "merge_faces": if(MergeElements.Merge(mesh,faces)==null) throw new InvalidOperationException("Merge failed."); break;
                    case "weld_vertices": mesh.WeldVertices(vertices,(float)a["radius"]); break;
                    case "merge_vertices":
                        // Keep one vertex index per face (required by ProBuilder);
                        // merge the shared-vertex group and their average position.
                        // Native MergeVertices can compact an index while a face
                        // still refers to it on meshes with partially split topology.
                        var mergePositions = mesh.positions.ToArray();
                        Vector3 mergedCenter = Vector3.zero;
                        foreach(int i in vertices) mergedCenter += mergePositions[i];
                        mergedCenter /= vertices.Length;
                        foreach(int i in vertices) mergePositions[i] = mergedCenter;
                        mesh.positions = mergePositions;
                        mesh.SetVerticesCoincident(vertices);
                        break;
                    case "split_vertices": mesh.SplitVertices(vertices); break;
                    case "set_material": mesh.SetMaterial(faces,MaterialValue(a)); break;
                    case "set_face_color": foreach(var face in faces) mesh.SetFaceColor(face,ColorValue(a["color"])); break;
                    case "set_smoothing": foreach(var face in faces) face.smoothingGroup=(int)a["group"]; break;
                    case "conform_normals": mesh.ConformNormals(faces); break;
                    case "flip_normals": foreach(var face in faces){var ix=face.indexes.ToArray(); for(int t=0;t+2<ix.Length;t+=3){int tmp=ix[t+1];ix[t+1]=ix[t+2];ix[t+2]=tmp;} face.SetIndexes(ix);} break;
                    case "center_pivot": mesh.CenterPivot(null); break;
                    case "set_pivot": mesh.SetPivot(Vector(a["position"])); break;
                    case "freeze_scale": mesh.FreezeScaleTransform(); break;
                    case "refresh_mesh": break;
                    case "repair_mesh": MeshValidation.RemoveDegenerateTriangles(mesh); MeshValidation.RemoveUnusedVertices(mesh); break;
                    default: throw new ArgumentException("Unknown geometry operation.");
                }
            }
            if(mesh.vertexCount<3 || mesh.vertexCount>65535 || mesh.faceCount<1) throw new InvalidOperationException("Operation produced invalid or oversized geometry.");
            EnsureValidTriangleIndices(mesh, action);
            mesh.ToMesh(); mesh.Refresh();
            if(collider!=null && filter!=null){ collider.sharedMesh=null; collider.sharedMesh=filter.sharedMesh; }
            EditorUtility.SetDirty(mesh);
        }
    }
}
