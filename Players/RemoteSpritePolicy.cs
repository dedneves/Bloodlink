namespace ULTRAKILL.Bloodlink.Players
{
    // SpriteController never stops: past zero the scale turns negative and
    // grows again, which shows any child sprite that has no fade of its own.
    internal static class RemoteSpritePolicy
    {
        internal static bool IsOver(float scale, float alpha, float shrinkSpeed, float fadeSpeed, bool blinking) =>
            shrinkSpeed > 0f && scale <= 0f || !blinking && fadeSpeed > 0f && alpha <= 0f;
    }
}
