using UnityEngine;
namespace ULTRAKILL.Bloodlink.Players
{
    internal sealed class RemoteMuzzleLightFade : MonoBehaviour
    {
        private Light[] lights;
        private float[] intensities;
        private float age;
        private void Awake()
        {
            lights = GetComponentsInChildren<Light>(true); intensities = new float[lights.Length];
            for (int i = 0; i < lights.Length; i++) intensities[i] = lights[i].intensity;
        }
        private void Update()
        {
            age += Time.deltaTime; float blend = Mathf.Clamp01(1f - age / .08f);
            for (int i = 0; i < lights.Length; i++) if (lights[i] != null)
            { lights[i].intensity = intensities[i] * blend; if (blend == 0f) lights[i].enabled = false; }
            if (blend == 0f) enabled = false;
        }
    }
}
