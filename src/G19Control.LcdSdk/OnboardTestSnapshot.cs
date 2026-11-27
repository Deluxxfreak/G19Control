namespace G19Control.LcdSdk;

/// <summary>One rendered row of the onboard-memory pattern test.</summary>
public sealed class OnboardTestRowSnapshot
{
    public string Name { get; init; } = "";

    public string Phase { get; init; } = "";

    public bool Passed { get; init; }

    public bool Failed { get; init; }

    public string Expected { get; init; } = "";

    public string Actual { get; init; } = "";

    public string Detail { get; init; } = "";
}

/// <summary>Read-only state handed to plugins while the onboard test runs.</summary>
public sealed class OnboardTestSnapshot
{
    public bool Available { get; init; }

    public bool Running { get; init; }

    public bool Finished { get; init; }

    public bool Passed { get; init; }

    public int Page { get; init; }

    public int Sector { get; init; }

    public string Phase { get; init; } = "";

    public int CurrentIndex { get; init; }

    public int Total { get; init; }

    public string Error { get; init; } = "";

    public long Heartbeat { get; init; }

    public IReadOnlyList<OnboardTestRowSnapshot> Rows { get; init; } = [];
}
