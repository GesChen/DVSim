using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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

	// a stopped or crashed batch resumes by starting it again: permutations whose outputs are complete are skipped
	[MenuItem("DVSim/Batch Run/Start (skip completed runs)")]
	static void Start() => Start(overwrite: false);

	[MenuItem("DVSim/Batch Run/Start (overwrite existing runs)")]
	static void StartOverwrite() => Start(overwrite: true);

	static void Start(bool overwrite) {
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

			// each entry: a number, a range "4-20", or "*" for every choice of that group
			string[] tokens = line.Split(new[] { ',', ' ', '\t', '_' }, StringSplitOptions.RemoveEmptyEntries);
			if (tokens.Length != manager.Variables.Count) {
				Debug.LogError($"Batch run: line {l + 1} \"{line}\" needs {manager.Variables.Count} entries ({string.Join(", ", manager.Variables.Select(v => v.name))})");
				return;
			}
			List<int[]> expanded;
			try {
				expanded = Expand(tokens.Select((t, i) => Choices(t, ChoiceCount(manager.Variables[i]))).ToList());
			} catch (FormatException) {
				Debug.LogError($"Batch run: line {l + 1} \"{line}\": use numbers, ranges like 4-20, or *");
				return;
			}

			bool isRange = tokens.Any(t => t == "*" || t.Contains('-'));
			foreach (int[] permutation in expanded) {
				if (IsValid(manager, permutation, out string error)) {
					permutations.Add(permutation);
				} else if (isRange) {
					Debug.LogWarning($"Batch run: line {l + 1}: skipping {string.Join(",", permutation)}, {error}");
				} else {
					Debug.LogError($"Batch run: line {l + 1} \"{line}\": {error}");
					return;
				}
			}
		}
		if (permutations.Count == 0) {
			Debug.LogError("Batch run: Manager > Batch Permutations is empty");
			return;
		}

		var queue = permutations.Select(p => string.Join(",", p)).Distinct().ToList();
		string[] sensors = manager.Sensors.Where(s => s != null && s.gameObject.activeSelf).Select(s => s.name).ToArray();

		// a post-process still writing into one of these folders would collide with a rerun
		string busy = queue.FirstOrDefault(p => sensors.Any(s => {
			string marker = Path.Combine(PermutationFolder(p), s, DVSMemory.PostProcessPendingFile);
			return File.Exists(marker) && (DateTime.Now - File.GetLastWriteTime(marker)).TotalSeconds < PostProcessTimeoutSeconds;
		}));
		if (busy != null) {
			Debug.LogError($"Batch run: post processing of {busy} is still running (postprocess.pending exists), start again once it's done");
			return;
		}

		if (!overwrite) {
			int before = queue.Count;
			queue = queue.Where(p => !IsComplete(p, sensors)).ToList();
			if (before != queue.Count)
				Debug.Log($"Batch run: skipping {before - queue.Count} already completed permutations");
			if (queue.Count == 0) {
				Debug.Log("Batch run: every permutation is already completed (use Start (overwrite existing runs) to redo them)");
				return;
			}
		}

		SessionState.SetString(KeyQueue, string.Join("\n", queue));
		Index = 0;
		CurrentPhase = Phase.Starting;
		Debug.Log($"Batch run: {queue.Count} permutations queued");
	}

	// finished outputs of a run that simulated to its end, for every active sensor
	static bool IsComplete(string permutation, string[] sensors) {
		string[] outputs = { DVConfig.eventsOut, DVConfig.colorVidOut, DVConfig.dataVidOut, DVConfig.bboxesOut };
		return sensors.Length > 0 && sensors.All(sensor => {
			string folder = Path.Combine(PermutationFolder(permutation), sensor);
			string meta = Path.Combine(folder, DVConfig.metadataFileName);
			return File.Exists(meta)
				&& Regex.IsMatch(File.ReadAllText(meta), "\"completed\"\\s*:\\s*true")
				&& !File.Exists(Path.Combine(folder, DVSMemory.PostProcessPendingFile))
				&& outputs.All(o => File.Exists(Path.Combine(folder, o)) && new FileInfo(Path.Combine(folder, o)).Length > 1024);
		});
	}

	[MenuItem("DVSim/Batch Run/Stop")]
	static void Stop() {
		if (CurrentPhase == Phase.Idle) return;
		CurrentPhase = Phase.Idle;
		if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
		Debug.Log("Batch run: stopped");
	}

	[MenuItem("DVSim/Batch Run/Start (skip completed runs)", true)]
	[MenuItem("DVSim/Batch Run/Start (overwrite existing runs)", true)]
	static bool CanStart() => CurrentPhase == Phase.Idle;

	[MenuItem("DVSim/Batch Run/Stop", true)]
	static bool CanStop() => CurrentPhase != Phase.Idle;

	static int ChoiceCount(DVVariable variable) =>
		variable.Variations.Count > 0 ? variable.Variations.Count : variable.transform.childCount;

	static List<int> Choices(string token, int count) {
		if (token == "*") return Enumerable.Range(0, count).ToList();
		int dash = token.IndexOf('-');
		if (dash > 0) {
			int from = int.Parse(token.Substring(0, dash)), to = int.Parse(token.Substring(dash + 1));
			return Enumerable.Range(from, Math.Max(0, to - from + 1)).ToList();
		}
		return new List<int> { int.Parse(token) };
	}

	// every combination of the per-group choices
	static List<int[]> Expand(List<List<int>> choices) {
		var result = new List<int[]> { new int[0] };
		foreach (List<int> options in choices)
			result = result.SelectMany(prefix => options.Select(o => prefix.Append(o).ToArray())).ToList();
		return result;
	}

	static bool IsValid(DVManager manager, int[] permutation, out string error) {
		if (permutation.Length != manager.Variables.Count) {
			error = $"needs {manager.Variables.Count} numbers ({string.Join(", ", manager.Variables.Select(v => v.name))})";
			return false;
		}
		for (int i = 0; i < permutation.Length; i++) {
			DVVariable variable = manager.Variables[i];
			int count = ChoiceCount(variable);
			if (permutation[i] < 0 || permutation[i] >= count) {
				error = $"index {permutation[i]} for {variable.name} is out of range (0-{count - 1})";
				return false;
			}
			// animations whose clip isn't in the project (e.g. gitignored mocap) would fail at runtime
			if (variable.Variations.Count == 0
				&& variable.transform.GetChild(permutation[i]).TryGetComponent(out DVO_PoseAnim anim)
				&& Resources.Load<GameObject>(anim.AnimObjAssetPath) == null) {
				error = $"{variable.name} {permutation[i]} ({anim.name}) clip \"{anim.AnimObjAssetPath}\" is not in Resources";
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
