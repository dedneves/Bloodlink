namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class WorldEpochPolicy
    {
        internal static bool IsSessionControl(MessageType type) => type == MessageType.Hello || type == MessageType.Welcome ||
            type == MessageType.Ping || type == MessageType.Pong || type == MessageType.Disconnect || type == MessageType.PlayerLeft ||
            type == MessageType.Kicked || type == MessageType.SessionRules || type == MessageType.PlayerProfile ||
            type == MessageType.LevelTransition || type == MessageType.JoinSessionState || type == MessageType.PartyRestart || type == MessageType.Voice;
        internal static bool Accept(MessageType type, ushort packetEpoch, ushort currentEpoch) => IsSessionControl(type) || packetEpoch == currentEpoch;
    }
}
