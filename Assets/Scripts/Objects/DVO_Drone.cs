using System.Linq;
using UnityEngine;

// drone flying a smooth random path in a box above the human, propellers spinning.
// the path is a sum of sines per axis with random periods/phases from the run's seed (stored in meta.json), so every
// run flies differently but stays reproducible. it faces where it flies and tilts into its acceleration like a quad.
// put it on the root of a drone model (e.g. Assets/Assets/drones/quad_drone.fbx) placed level, front facing +z.
// the whole drone is one labelled object: one id, one bbox over all of its parts
public class DVO_Drone : DVObject {
	[Header("Flight area")]
	public Vector3 center = new(0f, 2.6f, -1f);
	[Tooltip("horizontal half size of the flight box around center")]
	public float radius = 2.5f;
	[Tooltip("vertical half size of the flight box around center")]
	public float heightRange = 0.5f;
	[Tooltip("seconds per oscillation of each sine, shorter = faster and twistier")]
	public float minPeriod = 4f, maxPeriod = 12f;
	[Tooltip("0 = a new random path every run (from the run's seed), otherwise this fixed path")]
	public int seed = 0;

	[Header("Look")]
	[Tooltip("visible spin; real propellers (3000+ rpm) turn half a revolution per 100 fps simulation step and alias to a standstill")]
	public float propellerRPM = 600f;
	public float maxTiltDegrees = 20f;
	[Tooltip("applied to every visible part, e.g. Materials/drones/quad_drone")]
	public Material material;
	[Tooltip("parts whose name contains one of these are not rendered")]
	public string[] hiddenParts = { "MeshCollider" };
	public string propellerName = "Propeller";
	public string frontPartName = "Camera";

	Renderer[] visible;
	Transform[] propellers;
	Quaternion[] propellerRotations;
	Vector3[] propellerAxes;
	Quaternion modelToFlight; // from "level, facing +z" to the model's own orientation
	readonly float[,] amplitude = new float[3, Sines], omega = new float[3, Sines], phase = new float[3, Sines];
	const int Sines = 3;

	public override void Init() {
		visible = GetComponentsInChildren<Renderer>(true)
			.Where(r => {
				bool hidden = hiddenParts.Any(h => r.name.Contains(h));
				r.enabled = !hidden;
				return !hidden;
			}).ToArray();

		var block = new MaterialPropertyBlock();
		foreach (Renderer r in visible) {
			if (material != null) r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
			r.GetPropertyBlock(block);
			block.SetInteger("_ID", unchecked((int)ID)); // parts carry the drone's id in the segmentation pass
			r.SetPropertyBlock(block);
		}

		// propellers spin about their thinnest axis (they're flat discs)
		propellers = GetComponentsInChildren<Transform>(true).Where(t => t.name.Contains(propellerName)).ToArray();
		propellerRotations = propellers.Select(p => p.localRotation).ToArray();
		propellerAxes = propellers.Select(p => {
			MeshFilter filter = p.GetComponent<MeshFilter>();
			Vector3 size = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.size : Vector3.one;
			return size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
		}).ToArray();

		// the model's up = its propeller axis (pointing up), front = towards its camera part
		Vector3 up = Vector3.up;
		if (propellers.Length > 0) {
			up = propellers[0].TransformDirection(propellerAxes[0]).normalized;
			if (Vector3.Dot(up, Vector3.up) < 0) up = -up;
		}
		Transform front = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.Contains(frontPartName));
		Vector3 forward = front != null ? Vector3.ProjectOnPlane(front.position - transform.position, up) : Vector3.zero;
		if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(transform.forward, up);
		modelToFlight = Quaternion.Inverse(Quaternion.LookRotation(forward, up)) * transform.rotation;

		var random = new System.Random(seed != 0 ? seed : unchecked(DVConfig.Seed ^ (int)ID));
		for (int axis = 0; axis < 3; axis++) {
			float[] weights = Enumerable.Range(0, Sines).Select(_ => 0.2f + (float)random.NextDouble()).ToArray();
			float total = weights.Sum();
			for (int k = 0; k < Sines; k++) {
				float period = Mathf.Lerp(minPeriod, maxPeriod, (float)random.NextDouble());
				amplitude[axis, k] = (axis == 1 ? heightRange : radius) * weights[k] / total; // sums to the box size
				omega[axis, k] = 2f * Mathf.PI / period;
				phase[axis, k] = (float)random.NextDouble() * 2f * Mathf.PI;
			}
		}
	}

	public override void UpdateState(ulong time) {
		float t = (float)time / DVConfig.timeScale;

		Vector3 position = center, velocity = Vector3.zero, acceleration = Vector3.zero;
		for (int axis = 0; axis < 3; axis++) {
			for (int k = 0; k < Sines; k++) {
				float a = amplitude[axis, k], w = omega[axis, k], x = w * t + phase[axis, k];
				position[axis] += a * Mathf.Sin(x);
				velocity[axis] += a * w * Mathf.Cos(x);
				acceleration[axis] -= a * w * w * Mathf.Sin(x);
			}
		}

		// thrust points along acceleration + gravity compensation, limited tilt
		Vector3 up = Vector3.RotateTowards(Vector3.up, (acceleration + 9.81f * Vector3.up).normalized, maxTiltDegrees * Mathf.Deg2Rad, 0f);
		Vector3 heading = Vector3.ProjectOnPlane(velocity, Vector3.up);
		if (heading.sqrMagnitude < 1e-6f) heading = Vector3.forward;
		Vector3 forward = Vector3.ProjectOnPlane(heading, up);

		transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, up) * modelToFlight);

		float angle = propellerRPM / 60f * 360f * t;
		for (int i = 0; i < propellers.Length; i++) // neighbours spin in opposite directions
			propellers[i].localRotation = propellerRotations[i] * Quaternion.AngleAxis((i % 2 == 0 ? angle : -angle) + i * 37f, propellerAxes[i]);
	}

	public override DVSMemory.InterBBox GenerateBBoxExact(Camera camera) {
		if (visible == null || visible.Length == 0) return null;

		Bounds bounds = visible[0].bounds;
		foreach (Renderer r in visible) bounds.Encapsulate(r.bounds);

		Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
		for (int corner = 0; corner < 8; corner++) {
			Vector3 p = bounds.center + Vector3.Scale(bounds.extents, new Vector3(corner & 1, (corner >> 1) & 1, (corner >> 2) & 1) * 2 - Vector3.one);
			Vector2 s = camera.WorldToScreenPoint(p);
			min = Vector2.Min(min, s);
			max = Vector2.Max(max, s);
		}
		return new() { min = min, max = max, dist = (camera.transform.position - bounds.center).magnitude };
	}
}
