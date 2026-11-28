# MCP2UNITY-ProBuilderExtension

Optional **UPM package** that adds ProBuilder mesh tools to [MCP2UNITY](https://github.com/MusafirEx/MCP2UNITY). The core MCP2UNITY installation works normally **without** this extension or Unity ProBuilder.

## Install in Unity 2022.3 LTS

1. Install **MCP2UNITY core** first using Package Manager > **+** > **Add package from git URL**:
   ```text
   https://github.com/MusafirEx/MCP2UNITY.git
   ```
2. Install **ProBuilder** from Unity Registry (5.2.x for Unity 2022.3). The extension's package manifest also declares `com.unity.probuilder` as a dependency with baseline 5.2.2.
3. Install this optional extension from Git:
   ```text
   https://github.com/MusafirEx/MCP2UNITY-ProBuilderExtension.git
   ```
4. Let Unity finish importing, start/reconnect the MCP2UNITY PowerShell companion and enable **reviewed change sets** in the core bridge window.
5. Confirm 32 `unity_ext_prob_*` tools appear in MCP `tools/list`. Normal MCP2UNITY tools remain available.

**Why install MCP2UNITY first?** The core is distributed by Git URL. UPM's `package.json` dependencies cannot express that Git URL, so the extension explicitly references the installed core's Editor assembly (`WasimUnityMcpBridge.Editor`) instead. If the core isn't installed, this extension will not compile. The core does **not** add a ProBuilder dependency for projects that do not use it.

## MCP tool surface

| Tool | Description |
| --- | --- |
| `unity_ext_prob_inspect_mesh` | Read the selected or GlobalObjectId-targeted `ProBuilderMesh`: face and vertex counts, bounded face summary, bounds, transform and materials |
| `unity_ext_prob_create_shape` | Propose creation of all 13 native ShapeType primitives in the active saved scene |
| `unity_ext_prob_extrude_face` | Propose extrusion of a specified zero-based face index on an existing ProBuilder mesh |
| `unity_ext_prob_get_proposals` | Read pending proposals, optionally including completed proposals |
| `unity_ext_prob_batch_geometry` | Queue 2–3 existing geometry actions on one ProBuilder object under one Unity approval / Undo transaction |
| `unity_ext_prob_create_contour_from_scratch` | Reconstruct a NEW ProBuilder profile with real eye/other holes from manually drawn normalized contours, using the reference object's bounds only for size. Original mesh is read-only and never converted or copied |

**All write tools are proposal-only.** Approve/Reject buttons are available solely in Unity Editor at **Window > MCP2UNITY > ProBuilder Reviews**. The extension never exposes remote approval. A locally approved operation registers Unity Undo and marks the scene dirty for manual saving. On reload during a write, the proposal is marked `RecoveryRequired` rather than replayed.

Writes require stable Edit Mode, an already saved/clean scene, matching scene file hash, and, for face edits, matching mesh vertex/face counts. Prefab assets and instances are intentionally excluded from editing in this initial release.

### Example: Inspect selected ProBuilder object

```json
{"name":"unity_ext_prob_inspect_mesh","arguments":{"maximumFaces":16}}
```

### Example: Propose a cube

```json
{
  "name":"unity_ext_prob_create_shape",
  "arguments":{
    "shape":"Cube",
    "name":"MCP Block",
    "position":{"x":0,"y":1,"z":0},
    "scale":{"x":2,"y":2,"z":2},
    "summary":"Create a ProBuilder test block"
  }
}
```

### Example: Propose face extrusion

First use `unity_ext_prob_inspect_mesh` to obtain the real `globalObjectId`, face count, and face indexes. Then call:

```json
{
  "name":"unity_ext_prob_extrude_face",
  "arguments":{
    "targetId":"<globalObjectId from inspection>",
    "faceIndex":0,
    "distance":0.5,
    "summary":"Extrude selected face"
  }
}
```

`scale` sets **Transform.localScale**; it does not guarantee exact final dimensions for every ProBuilder primitive type. Dedicated UV editing, multi-object combine, parametric shape customization and prefab editing are not implemented. Public mesh APIs are used; internal classes are not invoked.

### Batch geometry: 2–3 tests in one approval

`unity_ext_prob_batch_geometry` accepts `targetId`, `summary`, and 2–3 ordered `steps`. Each step specifies an existing geometry action and its action-specific arguments. The extension validates step parameters when proposed, then revalidates each step against the live mesh during local approval. If any step fails, the entire Unity Undo group is reverted and the proposal is marked `RecoveryRequired`. Save the scene once after all steps are approved.

```json
{
  "name": "unity_ext_prob_batch_geometry",
  "arguments": {
    "targetId": "<GlobalObjectId from inspect_mesh>",
    "summary": "Sandbox three-step appearance and mesh-maintenance test",
    "steps": [
      {"action": "set_smoothing", "arguments": {"faceIndices": [5], "group": 1}},
      {"action": "set_face_color", "arguments": {"faceIndices": [5], "color": {"r": 0.2, "g": 0.7, "b": 0.3, "a": 1}}},
      {"action": "refresh_mesh", "arguments": {}}
    ]
  }
}
```

Do not rely on stale face/vertex indices after a topology-changing step; inspect again and create a new batch if uncertain. This new tool is additive: the original 30 ProBuilder tools remain supported, and regular MCP2UNITY remains independent.

## v0.3.1 — vertex safety and review recovery hotfix

- **Safe vertex deletion:** `delete_vertices` now removes faces referencing selected vertices before removing unused vertices. The ProBuilder `DeleteVertices` API alone does **not** retriangulate faces and previously produced out-of-bounds triangle indices.
- **Safe shared-vertex merging:** `merge_vertices` now moves selected vertices to their average position and groups them as coincident ProBuilder vertices, without destructive index compaction. The ProBuilder vertex count may remain unchanged, by design; verify shared-vertex/geometry results rather than assuming a count decrease.
- **Triangle-index validation:** every geometry write checks face triangle index bounds before calling `ToMesh()`. If invalid, the reviewed transaction is rolled back and marked for recovery.
- **Better failure diagnostics:** a failed batch records the failing step, exception message, and Unity Undo rollback result in `ProBuilder Reviews` and `get_proposals`.
- **Recovery UI:** `RecoveryRequired` proposals appear in the active queue and can be marked Rejected **only locally** using **Close Recovery / Reject**, after inspecting the scene and Undo history. This only closes the proposal record; it does not repair or undo the scene.
- **IMGUI layout fix:** Approve/Reject callbacks now run via `EditorApplication.delayCall` rather than mutating the queue mid-layout. Windows file-replacement problems have a best-effort fallback for proposal persistence.

**Upgrade:** in Unity Package Manager, refresh/update the extension's Git package to the latest main commit (v0.3.1), then allow the Editor to recompile and reopen **Window > MCP2UNITY > ProBuilder Reviews**. For an existing `RecoveryRequired` record, inspect the mesh first, close recovery locally, and repropose **small independent tests**. Do not reuse vertex/face indices from the pre-update mesh without reinspection.

**Verification status:** fixes are committed to the main repository but require fresh live EditMode testing after Unity installs the updated package. A successful Git commit alone does not prove successful Unity compilation or operation.

## v0.5.1 — Unity 2022.3 / ProBuilder 5.2 compilation fix and mandatory UPM metadata check

- Corrected missing `UnityEngine.ProBuilder.MeshOperations` using for the `ContainsDegenerateTriangles` extension.
- Replaced the non-public/inaccessible `ProBuilderMesh.mesh` reference with the public `MeshFilter.sharedMesh`.
- Qualified `System.Math.Min` and `System.Math.Max` to resolve the ambiguity with `UnityEngine.ProBuilder.Math`.
- Added `.github/scripts/validate_upm_meta.py` and `.github/workflows/unity-upm-meta.yml`. GitHub Actions now runs the metadata validator on each push to `main` and on PRs.

**Permanent release checklist for new repository items:** Every Unity-imported file and directory must be committed together with its matching `.meta` file. File metadata should include `fileFormatVersion: 2`, a unique 32-hex `guid`, and the proper importer; directory metadata additionally requires `folderAsset: yes`. Dot-prefixed paths such as `.github/` and `.gitignore` are excluded from Unity importing. A `.meta` file for an asset must never reuse another asset's GUID.

Run locally **before any commit** and confirm `PASSED`:

```bash
python3 .github/scripts/validate_upm_meta.py
```

The CI job is a safety net after pushing, not a substitute for running the preflight before pushing. If this check fails, repair missing/invalid metadata before releasing or asking Unity users to update the Git UPM package.

## v0.5.0 — new curved 3D helmet replica from scratch (ProBuilder Reviews)

The first `head_00_0` experiment only extruded a 2D silhouette into a thin 0.0277 m slab. The original model has **520 vertices**, **464 rendered triangles** and **0 native Unity quads** (it uses `MeshTopology.Triangles`), and its depth is approximately **0.3412 m**.

**v0.5.0 adds an entirely separate, 3D scratch-built ProBuilder object**. In Unity, open **Window > MCP2UNITY > ProBuilder Reviews** and click **Queue head_00_0 Curved 3D Replica**, then inspect and **Approve** the pending `create_curved_helmet_from_scratch` proposal. Save the scene after approval.

- New object: `MCP_ProBuilder_head_00_0_Curved3DReplica`, spaced to the right of both the source and older flat experiment. It never replaces either object.
- The source `head_00_0` is **read only** and contributes **only width, height, depth, position and orientation**. No original vertices, triangles, submesh geometry, mesh asset, materials, or animation data are copied or converted.
- The outline and eye-hole rings come from **manually authored** 2D contours in `Examples/head_00_0-scratch-profile.json`. Public ProBuilder polygon-with-holes triangulation starts a new, editable mesh. Its front/back cap triangles are divided into four, and all rim / eye-socket quad walls are split to match those cap midpoints without T-junctions.
- An **independent mathematical 3D surface** sculpts crown, brow, cheeks, nose and chin depth. The top horn tapers towards a thin tip. Geometry is rebuilt using ProBuilder APIs, with a default ProBuilder material, Undo registration, geometry validation, scene-hash guards, and local approval.
- Expected result based on the current hand-traced profile and algorithm: about **532 rendered triangles** (vs source **464**); the actual output must be confirmed from Unity's inspection tool after approval. Triangle counts alone do not guarantee visual similarity. This remains a procedural approximation, not a 1:1 recreation of the original artistic surface.

The tool remains opt-in. Do not approve any operation named `probuilderize` on the original source, and do not delete or replace the original object. If either validation or ProBuilder triangulation fails, the review system should report a failed proposal; inspect Unity Undo and Console before retrying.

## v0.4.4 — read-only source vs scratch mesh topology audit

The existing `unity_ext_prob_inspect_source_mesh` now returns `triangleCount`, `nativeQuadCount`, `triangulatedEquivalentCount`, and `submeshPrimitiveCounts` (index count and topology per submesh). These counts are read from Unity's public `Mesh.GetIndexCount` and `Mesh.GetTopology` without changing either mesh; a source imported as `MeshTopology.Triangles` has **zero native quads**, but may have surfaces that were authored as quads before triangulation.

The existing `unity_ext_prob_inspect_mesh` now returns `triangleCount`, `triangleFaceCount`, `quadFaceCount`, and `ngonFaceCount` across **all** ProBuilder faces, even when the preview is truncated. A ProBuilder quad face contains two rendered triangles; an N-gon may render as many triangles.

For the initial `head_00_0` scratch replica, Unity previously reported 258 vertices, 176 rendered triangles, 43 editable quad faces and 2 N-gon faces, with depth 0.02768 m compared with source depth 0.34116 m. The first version is a **2.5D silhouette extruded into a thin slab**, not a faithful replica of a curved three-dimensional helmet. It should be treated only as a geometry pipeline proof-of-concept. A real reconstruction needs independently authored 3D curvature, face and rim depth profiles, and eye-socket surfaces, with the source used solely as read-only visual reference.

## v0.4.3 — local ProBuilder Reviews queue for scratch helmet reconstruction

When the new `unity_ext_prob_create_contour_from_scratch` tool is registered by Unity but **not yet exposed by a ChatGPT/MCP connector's tool list**, open **Window > MCP2UNITY > ProBuilder Reviews** and select **Queue head_00_0 Scratch Replica**.

This control reads the bundled hand-authored `Examples/head_00_0-scratch-profile.json`, resolves the **one** existing ordinary `head_00_0` MeshFilter GameObject in the active saved/clean scene, fills its read-only GlobalObjectId, and **queues** the same guarded ProBuilder scratch-creation proposal without modifying any scene object.

You must **Approve** the pending `create_contour_from_scratch` proposal separately in ProBuilder Reviews and then **save the scene**. If an object with the planned output name already exists, or if a scratch proposal is pending, the queue action rejects duplicate requests. The original MeshFilter asset is never duplicated, modified, or converted.

The local queue button is a fallback for a client not exposing the new MCP tool; remote approval is still impossible and Unity Undo/scene-hash protections remain enforced.

## v0.4.2 — Unity Package Manager Examples import fix

- Added `Examples.meta` and `Examples/head_00_0-scratch-profile.json.meta` with stable, unique Unity GUIDs. Git UPM packages are immutable; without tracked `.meta` files, Unity ignores the Example folder and JSON file and emits import errors.
- The v0.4.1 `ProBuilderContourTools.cs.meta` compilation fix remains included. The `head_00_0` reconstruction preset will now be imported as a normal package asset.
- Upgrade the Git package to this main commit, let Unity reimport, verify Console and compilation, then approve a **new** scratch-built contour proposal for the selected source if the scene is clean.

## v0.4.1 — Unity Package Manager compilation hotfix

**Fix:** Added the missing `Editor/ProBuilderContourTools.cs.meta` file with a stable, unique Unity GUID. Git-installed UPM packages require importer metadata for new scripts; without it, the file exists in PackageCache but is absent from the `MCP2UNITY.ProBuilder.Editor` compilation list. This caused six `CS0103` errors referencing `ProBuilderContourTools` in Unity 2022.3.62f3.

Upgrade the Git package to **v0.4.1 main** using Unity Package Manager > Update (or the new main commit hash). Wait for reimport and a successful domain reload; verify `unity_ext_prob_create_contour_from_scratch` appears in MCP's tools list. Do not edit or convert the source mesh.

## v0.4.0 — from-scratch silhouette reconstruction (32 tools)

The new `unity_ext_prob_create_contour_from_scratch` tool creates an entirely **new editable ProBuilderMesh** using public ProBuilder `CreateShapeFromPolygon` with explicitly authored normalized 2D contours, optional real polygon holes, and extrusion. The reference GameObject is used only to read MeshFilter bounds and Transform for **size/orientation and side-by-side placement**. It does not copy any source vertex positions, triangle topology, mesh assets, GameObjects or materials; it does not convert or edit the source.

Required fields: `sourceId` (scene GlobalObjectId), `name`, `outline` (3–96 normalized XY points in [0,1]), `holes` (0–8 closed contours, 3–96 points each), `depthRatio` (0.005–0.5 of reference width), `offsetWidth` (1–5 reference widths to the source's right), and `summary`. Put holes in the opposite winding direction from the outer outline. Complex self-intersecting contours and exact surface curvature are not supported by this 2.5D reconstruction tool.

```json
{
  "sourceId": "<saved scene source GlobalObjectId>",
  "name": "ScratchProBuilderMask",
  "outline": [{"x":0.1,"y":0.1},{"x":0.9,"y":0.1},{"x":0.9,"y":0.9},{"x":0.1,"y":0.9}],
  "holes": [[{"x":0.4,"y":0.6},{"x":0.6,"y":0.6},{"x":0.6,"y":0.4},{"x":0.4,"y":0.4}]],
  "depthRatio": 0.08,
  "offsetWidth": 1.5,
  "summary": "Model a new profile with a real cutout, for a side-by-side ProBuilder test"
}
```

**Safety and review:** The creation request is queued to Window > MCP2UNITY > ProBuilder Reviews, not applied by MCP automatically. The original MeshFilter and its mesh remain unchanged. Save a clean scene before proposing, approve locally, and save again. A contour model is a **hand-authored approximation**, not a pixel-exact or topologically identical copy of a source model. Review the result visually and use subsequent ProBuilder geometry tools for refinement.

## Package design

- Separate Git UPM repository, no ProBuilder code in core MCP2UNITY.
- Editor-only assembly and direct ProBuilder runtime API.
- Registered via the core's `McpExtensionRegistry` API with separate `unity_ext_prob_` tool names.
- No runtime/player dependencies or installed-tool changes for users of core only.
- Source implementation is provided for Unity Editor testing; end-to-end Unity EditMode tests have **not yet been run** for this new package.

## License

MCP2UNITY core retains its own license. This extension is a separate repository; check its license terms before redistribution.

## v0.2.0 geometry tools

Inspected installed ProBuilder 5.2.4 source through MCP in Unity 2022.3.62f3. The following names all have the prefix `unity_ext_prob_`.

| Category | Added tools |
|---|---|
| Inspection | `inspect_geometry`, `inspect_source_mesh` |
| Conversion | `probuilderize` |
| Vertices | `move_vertices`, `delete_vertices`, `weld_vertices`, `merge_vertices`, `split_vertices` |
| Edges | `extrude_edges`, `bevel_edges`, `connect_edges` |
| Faces | `delete_faces`, `extrude_faces`, `connect_faces`, `triangulate_faces`, `merge_faces` |
| Appearance | `set_material`, `set_face_color`, `set_smoothing`, `conform_normals`, `flip_normals` |
| Pivot | `center_pivot`, `set_pivot`, `freeze_scale` |
| Maintenance | `refresh_mesh`, `repair_mesh` |

All 13 default primitives: Cube, Stair, CurvedStair, Prism, Cylinder, Plane, Door, Pipe, Cone, Sprite, Arch, Sphere, Torus. `inspect_geometry` provides zero-based indices, local positions, normals and edges; re-inspect after topology changes. `inspect_source_mesh` obtains the ID of a normal MeshFilter object before `probuilderize`. Geometry tools require a saved clean scene, explicit target ID, operation parameters and local approval. The review window displays parameters. Save after approval; Undo is grouped. Persistent mesh assets and prefab edits are excluded. No direct invocation of internal APIs. Compilation and geometry behavior require live Unity validation after UPM refresh.
