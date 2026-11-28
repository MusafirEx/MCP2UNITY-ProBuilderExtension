using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.SceneManagement;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    /// <summary>
    /// From-scratch sculpted shell for the hand-authored helmet profile.
    ///
    /// Uses ONLY a manually authored XY silhouette + hole loops and the
    /// reference MeshFilter.bounds (for proportions). No source mesh vertices,
    /// triangles, normals, UVs, assets, or materials are read/copied/converted.
    ///
    /// Unlike the thin contour extrusion this makes dense, independently
    /// sculpted front/back surfaces that occupy the reference's Z depth.
    /// </summary>
    internal static class ProBuilderCurvedHelmetTools
    {
        internal const string OutputName = "MCP_ProBuilder_head_00_0_Curved3DReplica";

        internal static ProBuilderMesh Apply(JObject record, Scene scene)
        {
            var args = record["arguments"] as JObject;
            if (args == null)
                throw new ArgumentException("Missing hand-authored contour arguments.");

            // Shared contour builder creates a fresh ProBuilderMesh and registers
            // its creation in Unity Undo. It never reads source mesh geometry.
            ProBuilderMesh mesh = ProBuilderContourTools.Apply(record, scene);
            var source = ProBuilderContourTools.GetReference(record);
            Bounds bounds = source.GetComponent<MeshFilter>().sharedMesh.bounds;
            float width = bounds.size.x;
            float height = bounds.size.y;
            float depth = bounds.size.z;

            if (depth < 0.0001f || width < 0.0001f || height < 0.0001f)
                throw new InvalidOperationException("Reference bounds too small to sculpt a 3D shell.");

            // ProBuilder created two triangulated caps (with true eye holes)
            // and side-wall quads from our manually authored contours.
            var originalPositions = mesh.positions.ToArray();
            var originalFaces = mesh.faces.ToArray();
            if (originalFaces.Length < 3 ||
                originalFaces[0].indexes.Count < 9 ||
                originalFaces[1].indexes.Count < 9)
                throw new InvalidOperationException("Expected two triangulated caps and hole-wall faces.");

            float seedMinZ = originalPositions.Min(p => p.z);
            float seedMaxZ = originalPositions.Max(p => p.z);
            if (seedMaxZ - seedMinZ < 0.000001f)
                throw new InvalidOperationException("The original scratch profile has no extrusion.");

            var newPositions = new List<Vector3>(originalPositions.Length * 3);
            foreach (Vector3 v in originalPositions)
                newPositions.Add(SculptPosition(v, width, height, depth, seedMinZ, seedMaxZ));

            var faces = new List<Face>(520);
            var midpoints = new Dictionary<ulong, int>();

            for (int faceId = 0; faceId < originalFaces.Length; faceId++)
            {
                Face sourceFace = originalFaces[faceId];
                int[] indices = sourceFace.indexes.ToArray();
                if (faceId > 1)
                {
                    // Cap-edge subdivisions must be matched on the wall:
                    // otherwise the bowed cap midpoint creates T-junctions
                    // against a straight, unsplit side wall. Split every
                    // wall quad into TWO real quads using the same analytic
                    // front/back midpoint positions as the caps.
                    AddSplitWall(faces, sourceFace, originalPositions,
                        newPositions, midpoints, width, height, depth,
                        seedMinZ, seedMaxZ);
                    continue;
                }

                // Front and rear start as flat N-gons triangulated with 2 holes.
                // Subdivide EVERY existing cap triangle into four triangles.
                // Original triangle winding is preserved throughout.
                int capSmoothingGroup = faceId == 0 ? 1 : 2;
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                    int ab = Midpoint(a, b, originalPositions, newPositions, midpoints,
                        width, height, depth, seedMinZ, seedMaxZ);
                    int bc = Midpoint(b, c, originalPositions, newPositions, midpoints,
                        width, height, depth, seedMinZ, seedMaxZ);
                    int ca = Midpoint(c, a, originalPositions, newPositions, midpoints,
                        width, height, depth, seedMinZ, seedMaxZ);

                    AddTriangle(faces, a, ab, ca, capSmoothingGroup);
                    AddTriangle(faces, ab, b, bc, capSmoothingGroup);
                    AddTriangle(faces, ca, bc, c, capSmoothingGroup);
                    AddTriangle(faces, ab, bc, ca, capSmoothingGroup);
                }
            }

            if (faces.Count < 200)
                throw new InvalidOperationException("The generated 3D shell contains too few faces.");
            if (faces.Any(f => f.indexes.Any(ix => ix < 0 || ix >= newPositions.Count)))
                throw new InvalidOperationException("Curved helmet triangulation contains an invalid vertex index.");

            // Rebuild the NEW ProBuilder object only. The original MeshFilter is
            // neither converted nor edited, nor is the old scratch replica.
            mesh.RebuildWithPositionsAndFaces(newPositions, faces);
            mesh.renderer.sharedMaterial = BuiltinMaterials.defaultMaterial;
            mesh.ToMesh();
            mesh.Refresh();

            if (mesh.ContainsDegenerateTriangles())
                throw new InvalidOperationException("Curved helmet contains degenerate triangles.");

            int triangleCount = mesh.faces.Sum(f => f.indexes.Count / 3);
            if (triangleCount < 400 || triangleCount > 700)
                throw new InvalidOperationException(
                    "Unexpected triangle count for the curved shell: " + triangleCount);

            var meshFilter = mesh.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
                throw new InvalidOperationException("New ProBuilder helmet has no generated MeshFilter mesh.");
            float actualDepth = meshFilter.sharedMesh.bounds.size.z;
            if (actualDepth < depth * 0.70f || actualDepth > depth * 1.20f)
                throw new InvalidOperationException(
                    "3D reconstruction depth differs too much from the reference bounds.");

            EditorUtility.SetDirty(mesh);
            EditorUtility.SetDirty(mesh.gameObject);
            return mesh;
        }

        private static void AddSplitWall(
            List<Face> destination, Face sourceFace, Vector3[] original,
            List<Vector3> positions, Dictionary<ulong, int> cache,
            float width, float height, float depth, float seedMinZ, float seedMaxZ)
        {
            int[] ids = sourceFace.distinctIndexes.ToArray();
            if (ids.Length != 4)
                throw new InvalidOperationException("Expected four wall quad vertices.");

            int[] first = ids.Where(i =>
                Mathf.Abs(original[i].x - original[ids[0]].x) < width * 0.00001f &&
                Mathf.Abs(original[i].y - original[ids[0]].y) < height * 0.00001f)
                .ToArray();
            int[] second = ids.Except(first).ToArray();
            if (first.Length != 2 || second.Length != 2)
                throw new InvalidOperationException("Could not pair wall front/back vertices.");

            int firstFront = original[first[0]].z > original[first[1]].z
                ? first[0] : first[1];
            int firstBack = firstFront == first[0] ? first[1] : first[0];
            int secondFront = original[second[0]].z > original[second[1]].z
                ? second[0] : second[1];
            int secondBack = secondFront == second[0] ? second[1] : second[0];

            int midFront = Midpoint(firstFront, secondFront, original, positions,
                cache, width, height, depth, seedMinZ, seedMaxZ);
            int midBack = Midpoint(firstBack, secondBack, original, positions,
                cache, width, height, depth, seedMinZ, seedMaxZ);

            int[] tri = sourceFace.indexes.ToArray();
            Vector3 originalNormal = Vector3.Cross(
                positions[tri[1]] - positions[tri[0]],
                positions[tri[2]] - positions[tri[0]]);

            AddQuad(destination, firstFront, firstBack, midFront, midBack,
                positions, originalNormal);
            AddQuad(destination, midFront, midBack, secondFront, secondBack,
                positions, originalNormal);
        }

        private static void AddQuad(
            List<Face> destination, int frontA, int backA, int frontB, int backB,
            List<Vector3> positions, Vector3 referenceNormal)
        {
            // ProBuilder quad triangulation, with winding verified against
            // the pre-existing (independently generated) wall face.
            var face = new Face(new[] {
                frontA, backA, frontB,
                backA, backB, frontB
            });
            Vector3 normal = Vector3.Cross(
                positions[backA] - positions[frontA],
                positions[frontB] - positions[frontA]);
            if (Vector3.Dot(normal, referenceNormal) < 0)
                face.Reverse();
            face.smoothingGroup = 0; // hard edge at every eye socket and rim
            destination.Add(face);
        }

        private static int Midpoint(
            int a, int b,
            Vector3[] originalPositions,
            List<Vector3> generatedPositions,
            Dictionary<ulong, int> cache,
            float width, float height, float depth, float seedMinZ, float seedMaxZ)
        {
            uint min = (uint)System.Math.Min(a, b);
            uint max = (uint)System.Math.Max(a, b);
            ulong key = ((ulong)min << 32) | max;
            int existing;
            if (cache.TryGetValue(key, out existing))
                return existing;

            // Average only the hand-authored ProBuilder polygon positions.
            // Re-evaluate the curved function at the edge's midpoint instead
            // of averaging two already-curved points (which would be faceted).
            Vector3 p = (originalPositions[a] + originalPositions[b]) * 0.5f;
            int result = generatedPositions.Count;
            generatedPositions.Add(SculptPosition(p, width, height, depth, seedMinZ, seedMaxZ));
            cache.Add(key, result);
            return result;
        }

        private static void AddTriangle(List<Face> faces, int a, int b, int c, int smoothingGroup)
        {
            if (a == b || b == c || c == a)
                throw new InvalidOperationException("Duplicate indexes in a sculpted triangle.");
            var face = new Face(new[] { a, b, c });
            face.smoothingGroup = smoothingGroup;
            faces.Add(face);
        }

        private static Vector3 SculptPosition(
            Vector3 p, float width, float height, float depth, float seedMinZ, float seedMaxZ)
        {
            float x = Mathf.Clamp(p.x / (width * 0.5f), -1f, 1f);
            float y = Mathf.Clamp(p.y / (height * 0.5f), -1f, 1f);
            float y01 = 0.5f * (y + 1f);

            // Elliptical 3D dome, eyebrow ridge, cheek fullness and tapered jaw.
            // Formulaic, original geometry is not sampled.
            float domeX = Mathf.Sqrt(Mathf.Max(0.02f, 1f - 0.80f * x * x));
            float domeY = Mathf.Sqrt(Mathf.Max(0.04f, 1f - 0.28f * y * y));
            float crown = domeX * domeY;
            float brow = Mathf.Exp(-Mathf.Pow((y - 0.05f) / 0.32f, 2f))
                       * Mathf.Max(0f, 1f - 0.45f * x * x);
            float cheek = Mathf.Exp(-Mathf.Pow((y + 0.38f) / 0.31f, 2f))
                        * Mathf.Exp(-Mathf.Pow((Mathf.Abs(x) - 0.58f) / 0.33f, 2f));
            float nose = Mathf.Exp(-Mathf.Pow(x / 0.20f, 2f))
                       * Mathf.Exp(-Mathf.Pow((y + 0.42f) / 0.30f, 2f));
            float chinTaper = Mathf.Lerp(0.86f, 1f, Mathf.Clamp01(y01 * 1.5f));

            float front = depth * (-0.11f + 0.61f * crown * chinTaper +
                                  0.055f * brow + 0.055f * cheek + 0.085f * nose);
            float back = depth * (-0.52f + 0.14f * crown);

            // The thin horn begins above the main dome near y01=0.78.
            // Taper front/back thickness towards its point.
            float horn = Mathf.SmoothStep(0f, 1f,
                Mathf.Clamp01((y01 - 0.77f) / 0.23f));
            front = Mathf.Lerp(front, depth * 0.055f, horn);
            back = Mathf.Lerp(back, -depth * 0.055f, horn);

            bool wasFront = Mathf.Abs(p.z - seedMaxZ) <= Mathf.Abs(p.z - seedMinZ);
            return new Vector3(p.x, p.y, wasFront ? front : back);
        }
    }
}
