using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public abstract class DVO_Vehicle : DVObject {
	// dynamically switch model based on distance to armature eg center of frame
	public DVO_VehicleLOD HiRes;
	public DVO_VehicleLOD LowRes;

	const float HiResDist = 20f;
	[HideInInspector] public bool UsingHiRes;

	public void UpdateModel() {
		Vector3 reference;
		if (DVManager.Instance.Playing)
			reference = DVManager.Instance.ArmatureInUse.transform.position;
		else reference = Vector3.zero;

		UsingHiRes = (transform.position - reference).sqrMagnitude < HiResDist * HiResDist;

		HiRes.gameObject.SetActive(UsingHiRes);
		LowRes.gameObject.SetActive(!UsingHiRes);
	}

	// dont override this
	public override void Init() {
		GenerateID();
		InitVehicle();
		HiRes.Init();
		LowRes.Init();

		Randomize();

		// the visible meshes are on the lod parts, not the root, so pass the id down for the segmentation pass
		foreach (var lod in new[] { HiRes, LowRes }) {
			if (lod.renderer == null) continue;
			var propertyBlock = new MaterialPropertyBlock();
			lod.renderer.GetPropertyBlock(propertyBlock);
			propertyBlock.SetInteger("_ID", unchecked((int)ID));
			lod.renderer.SetPropertyBlock(propertyBlock);
		}
	}

	protected abstract void InitVehicle();

	protected abstract void Randomize();

	public override DVSMemory.InterBBox GenerateBBoxExact(Camera camera) =>
		UsingHiRes ? HiRes.GenerateBBox(camera) : LowRes.GenerateBBox(camera);

}