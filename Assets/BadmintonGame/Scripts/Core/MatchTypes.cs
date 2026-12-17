namespace BadmintonGame.Core
{
    public enum MatchPhase
    {
        ReadyToStart = 0,
        Serving = 1,
        Rally = 2,
        PointOver = 3,
        MatchOver = 4
    }

    public enum ShotType
    {
        Serve = 0,
        Clear = 1,
        Drive = 2,
        Drop = 3,
        Smash = 4
    }
}
