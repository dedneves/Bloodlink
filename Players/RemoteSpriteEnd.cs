using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // Hides each flash sprite of a remote shot the moment its native fade ends.
    internal sealed class RemoteSpriteEnd : MonoBehaviour
    {
        private SpriteController[] sprites;
        private void Awake() => sprites = GetComponentsInChildren<SpriteController>(true);
        private void LateUpdate()
        {
            bool running = false;
            foreach (var sprite in sprites)
            {
                if (sprite == null || !sprite.gameObject.activeSelf) continue;
                float alpha = sprite.spr != null ? sprite.spr.color.a : 1f;
                if (RemoteSpritePolicy.IsOver(sprite.transform.localScale.x, alpha, sprite.shrinkSpeed, sprite.fadeSpeed, sprite.blinking))
                    sprite.gameObject.SetActive(false);
                else running = true;
            }
            if (!running) enabled = false;
        }
    }
}
