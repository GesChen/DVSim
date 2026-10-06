using UnityEngine;

// ball that rolls along a line (optionally back and forth) and/or bounces.
// place it resting on the floor in the editor; that position is the start point.
// spin always matches the distance travelled, so rolling looks right in both directions.
public class DVO_Ball : DVObject {
	[Header("Rolling")]
	public Vector3 direction = Vector3.right; // horizontal, normalized on init
	public float speed = 1f; // m/s, 0 = stays in place
	[Tooltip("0 = keep going in a straight line, otherwise roll back and forth over this distance")]
	public float travelDistance = 4f;

	[Header("Bouncing")]
	[Tooltip("apex height above the start point, 0 = no bouncing")]
	public float bounceHeight = 0f;
	public float bouncePeriod = 1f; // seconds per hop

	[Header("Timing")]
	public float timeOffset = 0f; // seconds, shifts where in its cycle the ball starts

	Vector3 startPosition;
	Quaternion startRotation;
	Vector3 dir;
	Vector3 spinAxis;
	float radius;

	public override void Init() {
		startPosition = transform.position;
		startRotation = transform.rotation;

		dir = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
		spinAxis = Vector3.Cross(Vector3.up, dir);
		float meshRadius = filter != null && filter.sharedMesh != null ? filter.sharedMesh.bounds.extents.x : 0.5f; // unity sphere mesh has radius 0.5
		radius = Mathf.Max(meshRadius * transform.lossyScale.x, 1e-4f);
	}

	public override void UpdateState(ulong time) {
		float t = (float)time / DVConfig.timeScale + timeOffset;

		// signed distance along dir, triangle wave when travelDistance > 0
		float s = speed * t;
		if (travelDistance > 0) {
			s = Mathf.PingPong(s, travelDistance);
		}

		// parabolic hops, touches the start height once per period
		float y = 0;
		if (bounceHeight > 0 && bouncePeriod > 0) {
			float u = Mathf.Repeat(t / bouncePeriod, 1f);
			y = 4f * bounceHeight * u * (1f - u);
		}

		transform.position = startPosition + dir * s + Vector3.up * y;
		transform.rotation = Quaternion.AngleAxis(s / radius * Mathf.Rad2Deg, spinAxis) * startRotation;
	}
}
