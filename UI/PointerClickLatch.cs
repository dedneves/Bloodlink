namespace ULTRAKILL.Bloodlink.UI
{
    internal sealed class PointerClickLatch<T> where T : class
    {
        private bool armed;
        private T pressed;
        internal bool Observe(bool held)
        {
            if (!armed && !held) armed = true;
            return armed;
        }
        internal void Press(T target) { if (armed) pressed = target; }
        internal T Release(T target, bool eligible)
        {
            var result = armed && eligible && ReferenceEquals(pressed, target) ? pressed : null;
            pressed = null;
            return result;
        }
        internal void Reset() { armed = false; pressed = null; }
    }
}
