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
5. Confirm four `unity_ext_prob_*` tools appear in MCP `tools/list`. Normal MCP2UNITY tools remain available.

**Why install MCP2UNITY first?** The core is distributed by Git URL. UPM's `package.json` dependencies cannot express that Git URL, so the extension explicitly references the installed core's Editor assembly (`WasimUnityMcpBridge.Editor`) instead. If the core isn't installed, this extension will not compile. The core does **not** add a ProBuilder dependency for projects that do not use it.

## MCP tool surface

| Tool | Description |
| --- | --- |
| `unity_ext_prob_inspect_mesh` | Read the selected or GlobalObjectId-targeted `ProBuilderMesh`: face and vertex counts, bounded face summary, bounds, transform and materials |
| `unity_ext_prob_create_shape` | Propose creation of Cube, Cylinder, Plane, Sphere, Stair or Prism in the active saved scene |
| `unity_ext_prob_extrude_face` | Propose extrusion of a specified zero-based face index on an existing ProBuilder mesh |
| `unity_ext_prob_get_proposals` | Read pending proposals, optionally including completed proposals |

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

`scale` sets **Transform.localScale**; it does not guarantee exact final dimensions for every ProBuilder primitive type. Advanced UV editing, material painting, beveling, and vertex editing are not implemented in this initial version.

## Package design

- Separate Git UPM repository, no ProBuilder code in core MCP2UNITY.
- Editor-only assembly and direct ProBuilder runtime API.
- Registered via the core's `McpExtensionRegistry` API with separate `unity_ext_prob_` tool names.
- No runtime/player dependencies or installed-tool changes for users of core only.
- Source implementation is provided for Unity Editor testing; end-to-end Unity EditMode tests have **not yet been run** for this new package.

## License

MCP2UNITY core retains its own license. This extension is a separate repository; check its license terms before redistribution.
