using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// writes a top-down occupancy map of the selected environment to Logs/floormap_<name>.txt,
// used to find open floor space for the human and the camera.
// a cell is an obstacle if any surface point sits between ObstacleMin and ObstacleMax above that cell's floor
public static class FloorMapExport {
	const float Cell = 0.1f;
	const float ObstacleMin = 0.15f;
	const float ObstacleMax = 1.9f;
	const float MaxExtent = 150f; // larger environments are cropped to the region below
	const float RegionHalfSize = 50f;

	[MenuItem("DVSim/Export Floor Map Of Selection")]
	static void Export() {
		GameObject root = Selection.activeGameObject;
		if (root == null) {
			Debug.LogError("Select an environment in the Hierarchy first");
			return;
		}

		// world space meshes; bounds from their vertices
		var meshes = new List<(Vector3[] verts, int[] tris)>();
		float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
		float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
		foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true)) {
			Mesh mesh = filter.sharedMesh;
			if (mesh == null) continue;
			Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
			Vector3[] verts = mesh.vertices.Select(v => toWorld.MultiplyPoint3x4(v)).ToArray();
			var tris = new List<int>();
			for (int s = 0; s < mesh.subMeshCount; s++)
				if (mesh.GetTopology(s) == MeshTopology.Triangles) tris.AddRange(mesh.GetTriangles(s));
			meshes.Add((verts, tris.ToArray()));
			foreach (Vector3 v in verts) {
				minX = Mathf.Min(minX, v.x); maxX = Mathf.Max(maxX, v.x);
				minZ = Mathf.Min(minZ, v.z); maxZ = Mathf.Max(maxZ, v.z);
			}
		}
		if (meshes.Count == 0) {
			Debug.LogError($"{root.name} has no meshes");
			return;
		}

		// huge environments (city): only the area around the world origin, where the human stands
		if (maxX - minX > MaxExtent || maxZ - minZ > MaxExtent) {
			minX = Mathf.Max(minX, -RegionHalfSize); maxX = Mathf.Min(maxX, RegionHalfSize);
			minZ = Mathf.Max(minZ, -RegionHalfSize); maxZ = Mathf.Min(maxZ, RegionHalfSize);
		}

		int nx = Mathf.CeilToInt((maxX - minX) / Cell) + 1;
		int nz = Mathf.CeilToInt((maxZ - minZ) / Cell) + 1;

		var floor = new float[nx, nz];
		var blocked = new bool[nx, nz];
		for (int i = 0; i < nx; i++)
			for (int j = 0; j < nz; j++)
				floor[i, j] = float.PositiveInfinity;

		bool Cell2D(Vector3 p, out int i, out int j) {
			i = (int)((p.x - minX) / Cell); j = (int)((p.z - minZ) / Cell);
			return i >= 0 && i < nx && j >= 0 && j < nz;
		}

		// big modelled triangles only have vertices at their corners, so sample points across each triangle
		long samples = 0;
		void ForEachSample(System.Action<Vector3> visit) {
			foreach (var (verts, tris) in meshes) {
				for (int t = 0; t < tris.Length; t += 3) {
					Vector3 a = verts[tris[t]], b = verts[tris[t + 1]], c = verts[tris[t + 2]];
					if (Mathf.Max(a.x, b.x, c.x) < minX || Mathf.Min(a.x, b.x, c.x) > maxX ||
						Mathf.Max(a.z, b.z, c.z) < minZ || Mathf.Min(a.z, b.z, c.z) > maxZ) continue;

					float longest = Mathf.Max((a - b).magnitude, (b - c).magnitude, (c - a).magnitude);
					int n = Mathf.Clamp(Mathf.CeilToInt(longest / (Cell * 0.5f)), 1, 4000);
					for (int u = 0; u <= n; u++)
						for (int w = 0; w <= n - u; w++)
							visit(a + (b - a) * ((float)u / n) + (c - a) * ((float)w / n));
				}
			}
		}

		ForEachSample(p => {
			samples++;
			if (Cell2D(p, out int i, out int j) && p.y < floor[i, j]) floor[i, j] = p.y;
		});
		ForEachSample(p => {
			if (!Cell2D(p, out int i, out int j)) return;
			float h = p.y - floor[i, j];
			if (h > ObstacleMin && h < ObstacleMax) blocked[i, j] = true;
		});

		var free = new List<float>();
		for (int i = 0; i < nx; i++)
			for (int j = 0; j < nz; j++)
				if (!blocked[i, j] && !float.IsInfinity(floor[i, j])) free.Add(floor[i, j]);
		free.Sort();
		float floorMedian = free.Count > 0 ? free[free.Count / 2] : float.NaN;

		var sb = new StringBuilder();
		sb.AppendLine($"environment: {root.name}");
		sb.AppendLine($"position: {root.transform.position.x} {root.transform.position.y} {root.transform.position.z}");
		sb.AppendLine($"cell: {Cell}  minX: {minX}  maxZ: {maxZ}  nx: {nx}  nz: {nz}  samples: {samples}");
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
		Debug.Log($"Floor map of {root.name} ({samples} samples) written to {path}");
	}
}
