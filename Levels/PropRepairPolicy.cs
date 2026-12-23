namespace ULTRAKILL.Bloodlink.Levels
{
    // Prop poses travel unreliably and a teammate closes only part of a gap with
    // each one. The pose a prop comes to rest in is therefore repeated once a
    // second for a while, and rarely after that.
    internal static class PropRepairPolicy
    {
        internal const float SettleSeconds = 5f, RestSeconds = 5f;
        internal const byte Times = 3;
        internal static float Interval(float sinceMoved, bool sleeping) => sleeping && sinceMoved > SettleSeconds ? RestSeconds : 1f;
        internal static bool Repeats(byte done, float sinceSent) => done < Times && sinceSent >= 1f;
    }
}
