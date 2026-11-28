using System;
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

        [MenuItem("Window/MCP2UNITY/ProBuilder Reviews")]
        internal static void Open()
        {
            GetWindow<ProBuilderReviewWindow>("ProBuilder MCP Reviews").Show();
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

            JArray proposals;
            try { proposals = ProBuilderProposalStore.List(_showHistory); }
            catch (Exception ex)
            {
                EditorGUILayout.HelpBox(ex.Message, MessageType.Error);
                return;
            }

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

                if (status == "Pending")
                {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("Approve", GUILayout.Width(110)))
                        Run(() => ProBuilderProposalStore.Approve(id), "Proposal applied. Save the scene.");
                    if (GUILayout.Button("Reject", GUILayout.Width(110)))
                        Run(() => ProBuilderProposalStore.Reject(id), "Proposal rejected.");
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndScrollView();
        }

        private void Run(Action operation, string success)
        {
            try { operation(); _message = success; _messageType = MessageType.Info; }
            catch (Exception ex) { _message = ex.Message; _messageType = MessageType.Error; }
            Repaint();
        }
    }
}
