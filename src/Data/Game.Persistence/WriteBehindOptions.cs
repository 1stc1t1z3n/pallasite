namespace Pallasite.Game.Persistence;

/// <summary>Configuration of the write-behind queue, section <c>WriteBehind</c></summary>
public class WriteBehindOptions
{
    /// <summary>
    /// Seconds (0 to 600; 0 does not drain) the queue drains at shutdown, counted from the moment it stops (the last service to stop). What an operator's
    /// supervisor must allow before it kills the process: this plus <see cref="OthersSeconds"/> (Docker's default is 10 s: raise it,
    /// for example <c>stop_grace_period: 60s</c>).
    /// </summary>
    [System.ComponentModel.DataAnnotations.Range(0, 600)]
    public int StopSeconds { get; set; } = 30;

    /// <summary>Seconds the services that stop before the queue may take; the host's shutdown time is the two together</summary>
    public const int OthersSeconds = 30;
}
