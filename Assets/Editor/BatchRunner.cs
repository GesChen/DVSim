using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// runs DVManager.BatchPermutations one after another: set the test permutation, play until the run hands its
// output to post processing, stop playing, wait until post processing removed its postprocess.pending markers,
// then the next one. progress lives in SessionState so it survives the script reloads around play mode
[InitializeOnLoad]
public static class BatchRunner {
	const string KeyQueue = "DVSim.Batch.Queue";
	const string KeyIndex = "DVSim.Batch.Index";
	const string KeyPhase = "DVSim.Batch.Phase";
	const string KeyPhaseStart = "DVSim.Batch.PhaseStart";
	const string KeyMarkers = "DVSim.Batch.Markers";

	const double StartTimeoutSeconds = 120; // simulation never started, e.g. a scene error
	const double PostProcessTimeoutSeconds = 30 * 60;

	enum Phase { Idle, Starting, Running, PostProcessing }

	static Phase CurrentPhase {
		get => (Phase)SessionState.GetInt(KeyPhase, 0);
		set {
			SessionState.SetInt(KeyPhase, (int)value);
			SessionState.SetString(KeyPhaseStart, EditorApplication.timeSinceStartup.ToString("R"));
		}
	}
	static double PhaseSeconds => EditorApplication.timeSinceStartup - double.Parse(SessionState.GetString(KeyPhaseStart, "0"));
	static string[] Queue => SessionState.GetString(KeyQueue, "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
	static int Index {
		get => SessionState.GetInt(KeyIndex, 0);
		set => SessionState.SetInt(KeyIndex, value);
	}

	static BatchRunner() {
		EditorApplication.update += Update;
	}

	[MenuItem("DVSim/Batch Run/Start")]
	static void Start() {
		if (EditorApplication.isPlayingOrWillChangePlaymode) {
			Debug.LogError("Batch run: stop play mode first");
			return;
		}
		DVManager manager = UnityEngine.Object.FindObjectOfType<DVManager>();
		if (manager == null) {
			Debug.LogError("Batch run: no DVManager in the open scene");
			return;
		}

		var permutations = new List<int[]>();
		string[] lines = (manager.BatchPermutations ?? "").Split('\n');
		for (int l = 0; l < lines.Length; l++) {
			string line = lines[l].Trim();
			if (line.Length == 0 || line.StartsWith("#")) continue;

			int[] permutation;
			try {
				permutation = line.Split(new[] { ',', ' ', '\t', '_' }, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
			} catch (FormatException) {
				Debug.LogError($"Batch run: line {l + 1} \"{line}\" is not a list of numbers");
				return;
			}
			if (!IsValid(manager, permutation, out string error)) {
				Debug.LogError($"Batch run: line {l + 1} \"{line}\": {error}");
				return;
			}
			permutations.Add(permutation);
		}
		if (permutations.Count == 0) {
			Debug.LogError("Batch run: Manager > Batch Permutations is empty");
			return;
		}

		SessionState.SetString(KeyQueue, string.Join("\n", permutations.Select(p => string.Join(",", p))));
		Index = 0;
		CurrentPhase = Phase.Starting;
		Debug.Log($"Batch run: {permutations.Count} permutations queued");
	}

	[MenuItem("DVSim/Batch Run/Stop")]
	static void Stop() {
		if (CurrentPhase == Phase.Idle) return;
		CurrentPhase = Phase.Idle;
		if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
		Debug.Log("Batch run: stopped");
	}

	[MenuItem("DVSim/Batch Run/Start", true)]
	static bool CanStart() => CurrentPhase == Phase.Idle;

	[MenuItem("DVSim/Batch Run/Stop", true)]
	static bool CanStop() => CurrentPhase != Phase.Idle;

	static bool IsValid(DVManager manager, int[] permutation, out string error) {
		if (permutation.Length != manager.Variables.Count) {
			error = $"needs {manager.Variables.Count} numbers ({string.Join(", ", manager.Variables.Select(v => v.name))})";
			return false;
		}
		for (int i = 0; i < permutation.Length; i++) {
			DVVariable variable = manager.Variables[i];
			int count = variable.Variations.Count > 0 ? variable.Variations.Count : variable.transform.childCount;
			if (permutation[i] < 0 || permutation[i] >= count) {
				error = $"index {permutation[i]} for {variable.name} is out of range (0-{count - 1})";
				return false;
			}
		}
		error = null;
		return true;
	}

	static string PermutationFolder(string permutation) =>
		Path.Combine(Application.dataPath, DVConfig.outputFolder, DVConfig.permutationFolder, permutation.Replace(',', '_'));

	static void Update() {
		switch (CurrentPhase) {
			case Phase.Starting: StartNext(); break;
			case Phase.Running: WatchRun(); break;
			case Phase.PostProcessing: WatchPostProcessing(); break;
		}
	}

	static void StartNext() {
		if (EditorApplication.isPlayingOrWillChangePlaymode) return;

		string[] queue = Queue;
		if (Index >= queue.Length) {
			CurrentPhase = Phase.Idle;
			Debug.Log($"Batch run: finished all {queue.Length} permutations");
			return;
		}

		DVManager manager = UnityEngine.Object.FindObjectOfType<DVManager>();
		if (manager == null) {
			Debug.LogError("Batch run: DVManager disappeared, stopping");
			CurrentPhase = Phase.Idle;
			return;
		}

		string permutation = queue[Index];
		var serialized = new SerializedObject(manager);
		serialized.FindProperty(nameof(DVManager.PermZeroTestRun)).boolValue = true;
		SerializedProperty indices = serialized.FindProperty(nameof(DVManager.TestPermutation));
		int[] values = permutation.Split(',').Select(int.Parse).ToArray();
		indices.arraySize = values.Length;
		for (int i = 0; i < values.Length; i++) indices.GetArrayElementAtIndex(i).intValue = values[i];
		serialized.ApplyModifiedPropertiesWithoutUndo();

		// stale markers from an earlier run of the same permutation would make us wait forever
		string folder = PermutationFolder(permutation);
		if (Directory.Exists(folder))
			foreach (string marker in Directory.GetFiles(folder, DVSMemory.PostProcessPendingFile, SearchOption.AllDirectories))
				File.Delete(marker);

		Debug.Log($"Batch run {Index + 1}/{queue.Length}: {permutation}");
		CurrentPhase = Phase.Running;
		EditorApplication.isPlaying = true;
	}

	static void WatchRun() {
		if (!EditorApplication.isPlaying) {
			if (EditorApplication.isPlayingOrWillChangePlaymode) return; // still entering play mode
			Debug.LogWarning("Batch run: play mode was stopped during a run, stopping the batch");
			CurrentPhase = Phase.Idle;
			return;
		}

		DVManager manager = UnityEngine.Object.FindObjectOfType<DVManager>();
		if (manager == null) return;

		if (manager.Frame == 0) {
			if (PhaseSeconds > StartTimeoutSeconds) {
				Debug.LogError("Batch run: simulation did not start (see Console errors), stopping the batch");
				Stop();
			}
			return;
		}
		if (manager.Playing) return;

		// finished simulating; wait until every active sensor has started its post processing
		string folder = PermutationFolder(Queue[Index]);
		string[] markers = manager.Sensors
			.Where(s => s != null && s.gameObject.activeSelf)
			.Select(s => Path.Combine(folder, s.name, DVSMemory.PostProcessPendingFile))
			.ToArray();
		if (!markers.All(File.Exists)) return;

		SessionState.SetString(KeyMarkers, string.Join("\n", markers));
		CurrentPhase = Phase.PostProcessing;
		EditorApplication.isPlaying = false;
	}

	static void WatchPostProcessing() {
		if (EditorApplication.isPlayingOrWillChangePlaymode) return;

		string[] markers = SessionState.GetString(KeyMarkers, "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
		if (markers.Any(File.Exists)) {
			if (PhaseSeconds < PostProcessTimeoutSeconds) return;
			Debug.LogError($"Batch run: post processing of {Queue[Index]} did not finish in {PostProcessTimeoutSeconds / 60} minutes, continuing");
		} else {
			Debug.Log($"Batch run: {Queue[Index]} done");
		}

		Index++;
		CurrentPhase = Phase.Starting;
	}
}
