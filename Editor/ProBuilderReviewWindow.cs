using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MusafirEx.MCP2UNITY.ProBuilder
{
    /// <summary>
    /// Only this local EditorWindow offers Approve/Reject. Neither operation is an MCP endpoint.
    /// </summary>
    internal sealed class ProBuilderReviewWindow : EditorWindow
    {
        private Vector2 _scroll;
        private string _message;
        private MessageType _messageType = MessageType.Info;
        private bool _showHistory;
        private bool _actionQueued;

        private double _nextRefreshTime;

        // The review queue is populated through MCP requests, not IMGUI input.
        // Keep an already-open review window fresh when new proposals arrive.
        private void OnEnable()
        {
            EditorApplication.update += RefreshPeriodically;
        }

        private void OnDisable()
        {
            EditorApplication.update -= RefreshPeriodically;
        }

        private void RefreshPeriodically()
        {
            if (EditorApplication.timeSinceStartup < _nextRefreshTime) return;
            _nextRefreshTime = EditorApplication.timeSinceStartup + 0.5d;
            Repaint();
        }

        [MenuItem("Window/MCP2UNITY/ProBuilder Reviews")]
        internal static void Open()
        {
            var window = GetWindow<ProBuilderReviewWindow>("ProBuilder MCP Reviews");
            window.Show();
            window.Focus();
            window.Repaint();
        }

        // Open the *extension* review window after a successful queued MCP edit,
        // so users do not mistakenly search for it in the core Change Sets tab.
        // Delay GUI operations until the current tool request returns to Unity.
        internal static void NotifyNewProposal()
        {
            EditorApplication.delayCall += Open;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("MCP2UNITY - ProBuilder Reviews", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "MCP tool calls only create proposals. Approve changes here on the Unity workstation. " +
                "Save the scene before proposing/applying; use Unity Undo to revert changes.",
                MessageType.Info);

            if (!string.IsNullOrEmpty(_message))
                EditorGUILayout.HelpBox(_message, _messageType);

            EditorGUILayout.BeginHorizontal();
            _showHistory = EditorGUILayout.ToggleLeft("Show completed and rejected", _showHistory, GUILayout.Width(210));
            if (GUILayout.Button("Refresh", GUILayout.Width(90))) Repaint();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            EditorGUI.BeginDisabledGroup(_actionQueued);
            if (GUILayout.Button("Queue head_00_0 Scratch Replica (flat)", GUILayout.Width(300)))
                QueueScratchExample(false);
            if (GUILayout.Button("Queue head_00_0 Curved 3D Replica", GUILayout.Width(300)))
                QueueScratchExample(true);
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.HelpBox(
                "Choose flat silhouette or NEW curved 3D helmet with real eye holes. " +
                "Both use the hand-authored profile and READ ONLY source head_00_0 bounds. " +
                "Neither converts, copies, or edits the reference. Review and approve separately.",
                MessageType.None);

            JArray proposals;
            try { proposals = ProBuilderProposalStore.List(_showHistory); }
            catch (Exception ex)
            {
                EditorGUILayout.HelpBox(ex.Message, MessageType.Error);
                return;
            }

            EditorGUILayout.LabelField("ProBuilder review queue", proposals.Count.ToString() + " proposal(s)");
            EditorGUILayout.HelpBox(
                "These proposals are independent from the core MCP2UNITY Change Sets window.",
                MessageType.None);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (proposals.Count == 0)
                EditorGUILayout.HelpBox("No ProBuilder proposals to review.", MessageType.None);

            foreach (JObject item in proposals)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                string id = (string)item["id"];
                string status = (string)item["status"];
                EditorGUILayout.LabelField(((string)item["action"] ?? (string)item["kind"]) + " [" + status + "]", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("ID", id);
                EditorGUILayout.LabelField("Scene", (string)item["scenePath"] ?? "");
                EditorGUILayout.LabelField("Summary", EditorStyles.miniBoldLabel);
                EditorGUILayout.SelectableLabel((string)item["summary"] ?? "", EditorStyles.wordWrappedLabel,
                    GUILayout.MinHeight(34));
                if (item["details"] != null)
                    EditorGUILayout.HelpBox(item["details"].ToString(Newtonsoft.Json.Formatting.Indented), MessageType.None);
                if (!string.IsNullOrEmpty((string)item["message"]))
                    EditorGUILayout.HelpBox((string)item["message"], MessageType.None);

                // Never mutate the queue during an IMGUI Layout/Repaint cycle.
                // A synchronous Approve can change its own row and cause EndLayoutGroup errors.
                EditorGUI.BeginDisabledGroup(_actionQueued);
                if (status == "Pending")
                {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("Approve", GUILayout.Width(110)))
                        QueueAction(id, true, false);
                    if (GUILayout.Button("Reject", GUILayout.Width(110)))
                        QueueAction(id, false, false);
                    EditorGUILayout.EndHorizontal();
                }
                else if (status == "RecoveryRequired")
                {
                    EditorGUILayout.HelpBox(
                        "Inspect the scene and Unity Undo history first. Closing recovery only changes this proposal's status; it does not undo mesh edits.",
                        MessageType.Warning);
                    if (GUILayout.Button("Close Recovery / Reject", GUILayout.Width(195)))
                        QueueAction(id, false, true);
                }
                EditorGUI.EndDisabledGroup();
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();
        }

        private void QueueScratchExample(bool curved)
        {
            if (_actionQueued) return;
            _actionQueued = true;

            // Do not change proposal collection during IMGUI Layout or Repaint.
            EditorApplication.delayCall += () =>
            {
                _actionQueued = false;
                Run(() =>
                {
                    const string presetPath =
                        "Packages/com.musafirex.mcp2unity.probuilder/Examples/head_00_0-scratch-profile.json";
                    var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(presetPath);
                    if (asset == null)
                        throw new InvalidOperationException(
                            "Scratch reconstruction preset not found at " + presetPath);

                    var preset = JObject.Parse(asset.text);
                    string referenceName = (string)preset["referenceObject"];
                    var arguments = preset["toolArguments"] as JObject;
                    if (arguments == null || referenceName != "head_00_0")
                        throw new InvalidOperationException("Scratch reconstruction preset is invalid.");

                    var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                    if (!scene.IsValid() || !scene.isLoaded || scene.isDirty)
                        throw new InvalidOperationException("Save a clean scene first (Ctrl+S).");

                    // Search the active scene only; never use a prefab asset or another scene.
                    var all = scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                        .Select(t => t.gameObject).ToArray();
                    var sources = all.Where(go =>
                        go.name == referenceName &&
                        go.GetComponent<MeshFilter>() != null &&
                        go.GetComponent<MeshRenderer>() != null &&
                        go.GetComponent<UnityEngine.ProBuilder.ProBuilderMesh>() == null)
                        .ToArray();
                    if (sources.Length != 1)
                        throw new InvalidOperationException(
                            "Expected exactly one ordinary MeshFilter object named " +
                            referenceName + " in this scene, found " + sources.Length + ".");

                    var args = (JObject)arguments.DeepClone();
                    if (curved)
                    {
                        // Second model, placed away from the existing flat replica.
                        // Never change the source object or old scratch mesh.
                        args["name"] = ProBuilderCurvedHelmetTools.OutputName;
                        args["offsetWidth"] = 2.7f;
                        args["summary"] = "From-scratch sculpted 3D ProBuilder helmet with true eye holes, curved dome, brow/cheeks/chin, and tapered horn. Read only reference bounds; do not copy, convert, edit, or duplicate source head_00_0 or flat replica.";
                    }
                    string newName = (string)args["name"];
                    if (all.Any(go => go.name == newName))
                        throw new InvalidOperationException(
                            "A GameObject named " + newName + " already exists. Inspect it before reproposing.");
                    string action = curved
                        ? "create_curved_helmet_from_scratch"
                        : "create_contour_from_scratch";
                    if (ProBuilderProposalStore.List(false).OfType<JObject>()
                        .Any(item => (string)item["action"] == action &&
                                     (string)item["status"] == "Pending"))
                        throw new InvalidOperationException(
                            "A similar scratch reconstruction proposal is already pending.");

                    args["sourceId"] = GlobalObjectId.GetGlobalObjectIdSlow(sources[0]).ToString();
                    // Queues only. The actual mesh is created solely on a second,
                    // explicit, local Approve click with Undo and scene hash guards.
                    if (curved)
                        ProBuilderProposalStore.ProposeCurvedHelmetLocally(args);
                    else
                        ProBuilderProposalStore.ProposeContourLocally(args);
                }, "Scratch mesh proposal queued. Inspect details and Approve locally.");
            };
        }

        private void QueueAction(string id, bool approve, bool recovery)
        {
            if (_actionQueued) return;
            _actionQueued = true;
            EditorApplication.delayCall += () =>
            {
                _actionQueued = false;
                if (recovery && !EditorUtility.DisplayDialog(
                        "Close ProBuilder Recovery",
                        "Only continue after inspecting the current scene and Unity Undo history. " +
                        "This marks the failed proposal as Rejected but does NOT repair or undo scene changes. Continue?",
                        "Mark Rejected", "Cancel"))
                {
                    Repaint();
                    return;
                }

                if (approve)
                    Run(() => ProBuilderProposalStore.Approve(id), "Proposal applied. Save the scene.");
                else
                    Run(() => ProBuilderProposalStore.Reject(id),
                        recovery ? "Recovery closed locally; verify scene before reproposing." : "Proposal rejected.");
            };
        }

        private void Run(Action operation, string success)
        {
            try { operation(); _message = success; _messageType = MessageType.Info; }
            catch (Exception ex) { _message = ex.Message; _messageType = MessageType.Error; }
            Repaint();
        }
    }
}
