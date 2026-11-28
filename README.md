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
5. Confirm 31 `unity_ext_prob_*` tools appear in MCP `tools/list`. Normal MCP2UNITY tools remain available.

**Why install MCP2UNITY first?** The core is distributed by Git URL. UPM's `package.json` dependencies cannot express that Git URL, so the extension explicitly references the installed core's Editor assembly (`WasimUnityMcpBridge.Editor`) instead. If the core isn't installed, this extension will not compile. The core does **not** add a ProBuilder dependency for projects that do not use it.

## MCP tool surface

| Tool | Description |
| --- | --- |
| `unity_ext_prob_inspect_mesh` | Read the selected or GlobalObjectId-targeted `ProBuilderMesh`: face and vertex counts, bounded face summary, bounds, transform and materials |
| `unity_ext_prob_create_shape` | Propose creation of all 13 native ShapeType primitives in the active saved scene |
| `unity_ext_prob_extrude_face` | Propose extrusion of a specified zero-based face index on an existing ProBuilder mesh |
| `unity_ext_prob_get_proposals` | Read pending proposals, optionally including completed proposals |
| `unity_ext_prob_batch_geometry` | Queue 2–3 existing geometry actions on one ProBuilder object under one Unity approval / Undo transaction |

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
