using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// adds an Animation choice for every clip in Assets/Resources/Mocap/captury that the scene doesn't use yet,
// copied from the existing captury animation (same armature type, scale, offset), appended at the end so
// existing indices keep their meaning. running it again only adds new clips
public static class CapturySync {
	const string ClipFolder = "Assets/Resources/Mocap/captury";
	const string ResourcePrefix = "Mocap/captury/";

	[MenuItem("DVSim/Sync Captury Animations")]
	static void Sync() {
		if (EditorApplication.isPlayingOrWillChangePlaymode) {
			Debug.LogError("Sync Captury Animations: stop play mode first");
			return;
		}
		DVManager manager = Object.FindObjectOfType<DVManager>();
		DVVariable animation = manager != null ? manager.Variables.FirstOrDefault(v => v.name == "Animation") : null;
		if (animation == null) {
			Debug.LogError("Sync Captury Animations: no Animation group in the Manager's Variables");
			return;
		}

		var existing = animation.GetComponentsInChildren<DVO_PoseAnim>(true);
		DVO_PoseAnim template = existing.FirstOrDefault(a => a.AnimObjAssetPath.StartsWith(ResourcePrefix));
		if (template == null) {
			Debug.LogError($"Sync Captury Animations: no existing animation loading from {ResourcePrefix} to copy settings from");
			return;
		}

		// clips must have the template's skeleton, otherwise the poses can't be applied to the same armature
		var templateBones = BoneNames(template.AnimObjAssetPath);
		if (templateBones == null) {
			Debug.LogError($"Sync Captury Animations: template clip {template.AnimObjAssetPath} not found in Resources");
			return;
		}

		var used = existing.Select(a => a.AnimObjAssetPath).ToHashSet();
		var clips = AssetDatabase.FindAssets("t:Model", new[] { ClipFolder })
			.Select(AssetDatabase.GUIDToAssetPath)
			.Where(p => Path.GetExtension(p).ToLowerInvariant() == ".fbx")
			.Select(p => ResourcePrefix + Path.GetFileNameWithoutExtension(p))
			.Where(p => !used.Contains(p))
			.OrderBy(p => p)
			.ToList();

		clips = clips.Where(clip => {
			var bones = BoneNames(clip);
			if (bones != null && bones.SetEquals(templateBones)) return true;
			Debug.LogWarning($"Sync Captury Animations: skipped {clip}, its skeleton doesn't match {template.AnimObjAssetPath} " +
				$"({(bones == null ? "not loadable" : $"{bones.Count} vs {templateBones.Count} bones")})");
			return false;
		}).ToList();

		if (clips.Count == 0) {
			Debug.Log("Sync Captury Animations: every captury clip is already in the Animation group");
			return;
		}

		foreach (string clip in clips) {
			GameObject copy = Object.Instantiate(template.gameObject, animation.transform);
			Undo.RegisterCreatedObjectUndo(copy, "Sync Captury Animations");
			copy.name = clip.Substring(ResourcePrefix.Length);
			copy.transform.SetAsLastSibling();

			var serialized = new SerializedObject(copy.GetComponent<DVO_PoseAnim>());
			serialized.FindProperty(nameof(DVO_PoseAnim.AnimObjAssetPath)).stringValue = clip;
			serialized.ApplyModifiedPropertiesWithoutUndo();

			Debug.Log($"Sync Captury Animations: added Animation {copy.transform.GetSiblingIndex()} = {copy.name}");
		}

		EditorSceneManager.MarkSceneDirty(animation.gameObject.scene);
		Debug.Log($"Sync Captury Animations: added {clips.Count} animations, save the scene to keep them");
	}

	// bones under the "root" bone; the file and armature object names above it differ per clip/performer
	static HashSet<string> BoneNames(string resourcePath) {
		GameObject model = Resources.Load<GameObject>(resourcePath);
		Transform root = model == null ? null : model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "root");
		return root == null ? null : root.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToHashSet();
	}
}
