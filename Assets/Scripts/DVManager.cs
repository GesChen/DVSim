using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class DVManager : Singleton<DVManager> {
	[Header("Simulation")]
	public ulong Frame; 
	public ulong Time; // ns
	public bool Playing;
	public System.Diagnostics.Stopwatch Stopwatch;

	public List<DVVariable> Variables;

	public List<DVS> Sensors;
	public List<DVObject> ImmediateObjects;
	public bool PermZeroTestRun;
	public bool RunCompleted { get; private set; } // simulated to the end, written to meta.json as "completed"
	[Tooltip("Used by the test run instead of all zeros, one index per entry in Variables. Leave empty for all zeros")]
	public int[] TestPermutation;
	[Tooltip("Stop each run after this many simulated seconds, 0 = full animation length")]
	public float MaxSimulatedSeconds;
	[Tooltip("DVSim > Batch Run > Start runs these one after another, one permutation per line like 0,0,0,0,0. Lines starting with # are ignored")]
	[TextArea(3, 20)] public string BatchPermutations;

	[Header("Scene")]
	public Transform Scene;
	public Transform ArmatureGroup;
	public DVO_Armature[] Armatures;
	public DVO_Armature ArmatureInUse;

	[HideInInspector] public double CurrentSceneLengthSeconds;
	
	public int[] CurrentPermutation { get; private set; }
	public List<int[]> SubPermutations { get; private set; } = new();

	public void Tick() {
		foreach (var obj in ImmediateObjects) {
			obj.UpdateState(Time);
		}

		foreach (var sensor in Sensors) {
			if (sensor.gameObject.activeSelf)
				sensor.Tick(Time);
		}

		Frame++;
		Time = (ulong)Math.Round(Frame * DVConfig.timeScale / DVConfig.simFPS);
	}

	private void Start() {
		Frame = 0;
		Time = 0;

#if UNITY_EDITOR
		EditorApplication.playModeStateChanged += state => {
			if (state == PlayModeStateChange.ExitingPlayMode) {
				Playing = false;
			}
		};
#endif

		var random = new System.Random();
		DVConfig.Seed = random.Next(int.MinValue, int.MaxValue);

		int[] permutation = TestPermutation != null && TestPermutation.Length > 0
			? TestPermutation
			: Enumerable.Repeat(0, Variables.Count).ToArray();

		if (PermZeroTestRun && !IsValidPermutation(permutation))
			return; // before sensors open any output

		InitSensors();

		PrecomputeAllCurObjIDs();

		if (PermZeroTestRun) {
			LoadPermutation(permutation, 0);

			StartCoroutine(SimulateCurrentScene());
		}
	}

	bool IsValidPermutation(int[] permutation) {
		if (permutation.Length != Variables.Count) {
			Debug.LogError($"Test permutation needs {Variables.Count} numbers ({string.Join(", ", Variables.Select(v => v.name))}), got {permutation.Length}");
			return false;
		}

		for (int i = 0; i < permutation.Length; i++) {
			DVVariable variable = Variables[i];
			int count = variable.Variations.Count > 0 ? variable.Variations.Count : variable.Objects.Count;
			if (permutation[i] < 0 || permutation[i] >= count) {
				Debug.LogError($"Test permutation index {permutation[i]} for {variable.name} is out of range, it has {count} choices (0-{count - 1})");
				return false;
			}
		}

		return true;
	}

	void InitSensors() {
		foreach (var sensor in Sensors) {
			if (sensor.gameObject.activeSelf)
				sensor.Init();
		}
	}

	void LoadPermutation(int[] permutation, int iteration) {
		if (permutation.Length != Variables.Count) {
			Debug.LogError("Cannot load permutation: incorrect permutation array length");
			return;
		}

		CurrentPermutation = permutation;

		Armatures = ArmatureGroup.GetComponentsInChildren<DVO_Armature>();

		ImmediateObjects.Clear();
		SubPermutations.Clear();

		for (int i = 0; i < permutation.Length; i++) {
			DVVariable variable = Variables[i];
			variable.ApplySubPermutation(permutation[i], iteration);

			SubPermutations.Add(variable.activeObjects);
			ImmediateObjects.AddRange(variable.activeObjects
				.Select(i => variable.Objects[i]).ToArray());
		}

		// very specific order

		// init animation
		foreach (var obj in ImmediateObjects)
			if (obj is DVO_PoseAnim anim) {
				// find armature type from the animation
				string tatype = anim.TargetArmatureType;
				ArmatureInUse = Armatures.First(a => a.Type == tatype);

				anim.Init();
				CurrentSceneLengthSeconds = (double)anim.Animation.Poses.Length / anim.Animation.fps;
				break;
			}
		
		// init humanmodel
		foreach (var obj in ImmediateObjects) 
			if (obj is DVO_HumanModel model) {
				model.Init();
				model.SetToCurArmature();
				break;
			}


		foreach (var obj in ImmediateObjects) {
			obj.Init();
		}
	}

	IEnumerator SimulateCurrentScene() {
		Frame = 0;

		Stopwatch = new();
		Stopwatch.Start();

		yield return null;

		PrepareAllSensors();

		try {
			Playing = true;
			double lengthSeconds = MaxSimulatedSeconds > 0
				? Math.Min(CurrentSceneLengthSeconds, MaxSimulatedSeconds)
				: CurrentSceneLengthSeconds;
			while (Time < lengthSeconds * DVConfig.timeScale) {
				if (Playing) {
					for (int i = 0; i<5; i++)
						Tick();
				} else
					break;

				// dont freeze the player
				yield return new WaitForEndOfFrame();
			}
			RunCompleted = Time >= lengthSeconds * DVConfig.timeScale; // false if stopped early
			Playing = false;
		} finally { // ensure cleanup occurs
			CleanupSensors();
		}
	}

	private void OnDisable() {
		CleanupSensors();
	}

	protected override void OnDestroy() {
		CleanupSensors();

		base.OnDestroy();
	}

	private void OnApplicationQuit() {
		CleanupSensors();
	}

	void CleanupSensors() {
		foreach (var sensor in Sensors) {
			if (sensor == null) continue;

			if (sensor.gameObject.activeSelf)
				sensor.Cleanup();
		}
	}

	void PrepareAllSensors() {
		foreach (var sensor in Sensors)
			if (sensor.gameObject.activeSelf)
				sensor.Prepare(CurrentPermutation);
	}
	
	public void PrecomputeAllCurObjIDs() {
		// only static ones, not new sub objects from instantiation
		var allCurObjs = Scene.GetComponentsInChildren<DVObject>(true);

		foreach (var obj in allCurObjs) {
			obj.GenerateID();
		}
	}

	public void LoadLighting(DVO_Lighting lighting) {
		foreach (var obj in ImmediateObjects) {
			if (obj is DVO_Lighting lightingObj)
				lightingObj.gameObject.SetActive(false);
		}

		lighting.gameObject.SetActive(true);
		lighting.Init();
		Debug.Log($"Loaded lighting \"{lighting.Label}\"");
	}

	// if this causes lag, implement a cache system for repeated same frame calls to this
	public List<DVObject> GetAllDVObjectsThisFrame() {
		var objs = ImmediateObjects.ToList();
		foreach (var imo in ImmediateObjects) {
			objs.AddRange(imo.GetSubObjects());
		}

		return objs;
	}
}