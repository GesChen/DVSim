using System.Collections.Generic;
using UnityEngine;

// one choice of the "Camera Motion" permutation group: moves a sensor camera during the run.
//   Static: leaves the camera where it is in the scene
//   Orbit:  circles the target at a varying radius / height, random start angle, direction and speed, aimed at it
//   Swing:  stays in place, holds on the target, pans away so it leaves the view, holds, pans back, repeats
// random parts come from the run's seed (stored in meta.json), so runs differ but are reproducible.
// it runs before the sensors each step; a DVM_HandheldTremor on the camera shakes on top of this motion
public class DVO_CameraMotion : DVObject {
	public enum Mode { Static, Orbit, Swing }

	public Mode mode;
	[Tooltip("the sensor camera to move, e.g. Cameras/camera 2")]
	public Transform cameraTransform;
	[Tooltip("point the orbit circles and aims at; the human stands at the origin")]
	public Vector3 target = new(0f, 0.9f, 0f);
	[Tooltip("0 = random every run (from the run's seed), otherwise fixed")]
	public int seed = 0;

	[Header("Orbit")]
	public float minRadius = 2.8f, maxRadius = 4f;
	public float minHeight = 1.2f, maxHeight = 2f;
	[Tooltip("degrees per second around the target")]
	public float minSpeed = 10f, maxSpeed = 30f;
	[Tooltip("extra back-and-forth on the orbit angle, degrees")]
	public float wobble = 20f;

	[Header("Swing")]
	[Tooltip("pan angle away from the target, degrees; more than ~50 takes the human fully out of the 60 degree view")]
	public float minAway = 55f, maxAway = 85f;
	[Tooltip("seconds spent holding on / away from the target")]
	public float minHold = 1f, maxHold = 3f;
	[Tooltip("seconds per pan")]
	public float minPan = 0.8f, maxPan = 2f;

	const float SwingScheduleSeconds = 600f;

	Vector3 restPosition;
	Quaternion restRotation;
	DVM_HandheldTremor tremor;
	System.Random random;

	// orbit
	float startAngle, direction, speed, wobbleOmega, wobblePhase;
	float radiusOmega, radiusPhase, heightOmega, heightPhase;

	// swing: yaw keyframes (time, yaw), eased in between
	readonly List<(float t, float yaw)> swing = new();

	public override void Init() {
		if (cameraTransform == null) {
			Debug.LogError($"{name}: no camera assigned");
			return;
		}
		restPosition = cameraTransform.position;
		restRotation = cameraTransform.rotation;
		tremor = cameraTransform.GetComponent<DVM_HandheldTremor>();
		random = new System.Random(seed != 0 ? seed : unchecked(DVConfig.Seed ^ (int)ID));

		startAngle = Range(0f, 360f);
		direction = random.Next(2) == 0 ? -1f : 1f;
		speed = Range(minSpeed, maxSpeed);
		wobbleOmega = 2f * Mathf.PI / Range(6f, 14f);
		wobblePhase = Range(0f, 2f * Mathf.PI);
		radiusOmega = 2f * Mathf.PI / Range(8f, 16f);
		radiusPhase = Range(0f, 2f * Mathf.PI);
		heightOmega = 2f * Mathf.PI / Range(7f, 15f);
		heightPhase = Range(0f, 2f * Mathf.PI);

		swing.Clear();
		float time = Range(minHold, maxHold);
		swing.Add((0f, 0f));
		swing.Add((time, 0f));
		while (time < SwingScheduleSeconds) {
			float away = Range(minAway, maxAway) * (random.Next(2) == 0 ? -1f : 1f);
			time += Range(minPan, maxPan); swing.Add((time, away));
			time += Range(minHold, maxHold); swing.Add((time, away));
			time += Range(minPan, maxPan); swing.Add((time, 0f));
			time += Range(minHold, maxHold); swing.Add((time, 0f));
		}
	}

	float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

	public override void UpdateState(ulong time) {
		if (cameraTransform == null || mode == Mode.Static) return;

		float t = (float)time / DVConfig.timeScale;
		Vector3 position = restPosition;
		Quaternion rotation = restRotation;

		if (mode == Mode.Orbit) {
			float angle = (startAngle + direction * speed * t + wobble * Mathf.Sin(wobbleOmega * t + wobblePhase)) * Mathf.Deg2Rad;
			float radius = Mathf.Lerp(minRadius, maxRadius, 0.5f + 0.5f * Mathf.Sin(radiusOmega * t + radiusPhase));
			float height = Mathf.Lerp(minHeight, maxHeight, 0.5f + 0.5f * Mathf.Sin(heightOmega * t + heightPhase));
			position = new Vector3(target.x + radius * Mathf.Sin(angle), height, target.z + radius * Mathf.Cos(angle));
			rotation = Quaternion.LookRotation(target - position, Vector3.up);
		} else if (mode == Mode.Swing) {
			rotation = Quaternion.AngleAxis(SwingYaw(t), Vector3.up) * restRotation;
		}

		cameraTransform.position = position;
		if (tremor != null && tremor.enabled) tremor.SetBaseRotation(rotation);
		else cameraTransform.rotation = rotation;
	}

	float SwingYaw(float t) {
		for (int i = 1; i < swing.Count; i++) {
			if (t <= swing[i].t) {
				var (t0, y0) = swing[i - 1];
				var (t1, y1) = swing[i];
				return Mathf.Lerp(y0, y1, Mathf.SmoothStep(0f, 1f, (t - t0) / Mathf.Max(t1 - t0, 1e-4f)));
			}
		}
		return swing[^1].yaw;
	}

	// not a visible object
	public override DVSMemory.InterBBox GenerateBBoxExact(Camera camera) => null;
}
