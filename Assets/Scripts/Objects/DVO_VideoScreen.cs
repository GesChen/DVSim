using System.Linq;
using UnityEngine;

// screen showing a video as a sequence of frames, driven by simulation time (unity's VideoPlayer runs on
// wall clock time, which the simulation doesn't). put the frames in a folder under a Resources folder,
// file names sorted in playback order, e.g. Assets/Resources/Videos/<name>/f0001.jpg ...
// to convert a video: ffmpeg -i in.mp4 -vf fps=25,scale=320:-2 -q:v 3 Assets/Resources/Videos/<name>/f%04d.jpg
public class DVO_VideoScreen : DVObject {
	[Tooltip("frames folder relative to a Resources folder, e.g. Videos/testpattern")]
	public string framesResourcePath = "Videos/testpattern";
	public float fps = 25f;
	public bool loop = true;
	public float timeOffset = 0f; // seconds into the video at simulation start
	public float brightness = 1f; // emission multiplier

	Texture2D[] frames;
	Material material;
	int shownFrame = -1;

	public override void Init() {
		frames = Resources.LoadAll<Texture2D>(framesResourcePath).OrderBy(t => t.name).ToArray();
		if (frames.Length == 0)
			Debug.LogError($"{name}: no frames found in Resources/{framesResourcePath}");

		// screens emit their own light: black lit surface with the frame as emission.
		// not the Unlit shader, its pass isn't drawn by the id/depth render feature (UniversalForward only)
		if (Renderer != null) {
			material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
			material.SetColor("_BaseColor", Color.black);
			material.SetFloat("_Smoothness", 0.3f);
			material.EnableKeyword("_EMISSION");
			material.SetColor("_EmissionColor", Color.white * brightness);
			Renderer.material = material;
		}
		shownFrame = -1;
	}

	public override void UpdateState(ulong time) {
		if (material == null || frames.Length == 0) return;

		float t = (float)time / DVConfig.timeScale + timeOffset;
		int frame = Mathf.Max(0, (int)(t * fps));
		frame = loop ? frame % frames.Length : Mathf.Min(frame, frames.Length - 1);
		if (frame == shownFrame) return;

		shownFrame = frame;
		material.SetTexture("_EmissionMap", frames[frame]);
	}
}
