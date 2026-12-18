namespace ObraDinnMP.Net
{
    public enum SessionRole : byte
    {
        None = 0,
        Host = 1,
        Client = 2
    }

    public enum PacketType : byte
    {
        HandshakeReq = 1,
        HandshakeAck = 2,
        PeerList = 3,

        FullSaveSnapshot = 10,
        DeltaInventory = 11,
        DeltaMoment = 12,
        DeltaDisaster = 13,
        DeltaFace = 14,
        DeltaBookmark = 15,
        CorrectFatesReveal = 16,

        SceneTransition = 20,
        WatchSequence = 21,
        PropInteract = 22,
        QuestSync = 23,
        WorldStateSnapshot = 24,
        DialogSync = 25,

        PlayerTransform = 30
    }

    public enum SceneKind : byte
    {
        Title = 0,
        Intro = 1,
        StartingShip = 2,
        Exploring = 3,
        Moment = 4,
        Tally = 5,
        Credits = 6
    }

    public enum WatchAction : byte
    {
        StartEnterMoment = 1,
        CancelEnterMoment = 2,
        StartHunt = 3,
        StartInception = 4,
        StartPullCorpse = 5
    }
}
