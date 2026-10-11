using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// writes a top-down occupancy map of the selected environment to Logs/floormap_<name>.txt,
// used to find open floor space for the human and the camera.
// a cell is an obstacle if any vertex sits between ObstacleMin and ObstacleMax above that cell's floor
public static class FloorMapExport {
	const float Cell = 0.1f;
	const float ObstacleMin = 0.15f;
	const float ObstacleMax = 1.9f;

	[MenuItem("DVSim/Export Floor Map Of Selection")]
	static void Export() {
		GameObject root = Selection.activeGameObject;
		if (root == null) {
			Debug.LogError("Select an environment in the Hierarchy first");
			return;
		}

		var verts = new List<Vector3>();
		var buffer = new List<Vector3>();
		foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true)) {
			if (filter.sharedMesh == null) continue;
			filter.sharedMesh.GetVertices(buffer);
			Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
			foreach (Vector3 v in buffer) verts.Add(toWorld.MultiplyPoint3x4(v));
		}
		if (verts.Count == 0) {
			Debug.LogError($"{root.name} has no meshes");
			return;
		}

		float minX = verts.Min(v => v.x), maxX = verts.Max(v => v.x);
		float minZ = verts.Min(v => v.z), maxZ = verts.Max(v => v.z);
		int nx = Mathf.CeilToInt((maxX - minX) / Cell) + 1;
		int nz = Mathf.CeilToInt((maxZ - minZ) / Cell) + 1;

		var floor = new float[nx, nz];
		var blocked = new bool[nx, nz];
		for (int i = 0; i < nx; i++)
			for (int j = 0; j < nz; j++)
				floor[i, j] = float.PositiveInfinity;

		int Ix(float x) => Mathf.Clamp((int)((x - minX) / Cell), 0, nx - 1);
		int Iz(float z) => Mathf.Clamp((int)((z - minZ) / Cell), 0, nz - 1);

		foreach (Vector3 v in verts) {
			int i = Ix(v.x), j = Iz(v.z);
			if (v.y < floor[i, j]) floor[i, j] = v.y;
		}
		foreach (Vector3 v in verts) {
			int i = Ix(v.x), j = Iz(v.z);
			float h = v.y - floor[i, j];
			if (h > ObstacleMin && h < ObstacleMax) blocked[i, j] = true;
		}

		var free = new List<float>();
		for (int i = 0; i < nx; i++)
			for (int j = 0; j < nz; j++)
				if (!blocked[i, j] && !float.IsInfinity(floor[i, j])) free.Add(floor[i, j]);
		free.Sort();
		float floorMedian = free.Count > 0 ? free[free.Count / 2] : float.NaN;

		var sb = new StringBuilder();
		sb.AppendLine($"environment: {root.name}");
		sb.AppendLine($"position: {root.transform.position.x} {root.transform.position.y} {root.transform.position.z}");
		sb.AppendLine($"cell: {Cell}  minX: {minX}  maxZ: {maxZ}  nx: {nx}  nz: {nz}  vertices: {verts.Count}");
		sb.AppendLine($"median free floor height: {floorMedian}");
		sb.AppendLine("rows go from maxZ down to minZ, columns from minX to maxX");
		sb.AppendLine("'.' free floor  '#' obstacle  ' ' no geometry");
		for (int j = nz - 1; j >= 0; j--) {
			for (int i = 0; i < nx; i++)
				sb.Append(float.IsInfinity(floor[i, j]) ? ' ' : blocked[i, j] ? '#' : '.');
			sb.AppendLine();
		}
		sb.AppendLine("floor heights (row major like above, NaN = no geometry):");
		for (int j = nz - 1; j >= 0; j--)
			sb.AppendLine(string.Join(" ", Enumerable.Range(0, nx).Select(i => float.IsInfinity(floor[i, j]) ? "NaN" : floor[i, j].ToString("0.00"))));

		string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs", $"floormap_{root.name}.txt");
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		File.WriteAllText(path, sb.ToString());
		Debug.Log($"Floor map of {root.name} ({verts.Count} vertices) written to {path}");
	}
}
