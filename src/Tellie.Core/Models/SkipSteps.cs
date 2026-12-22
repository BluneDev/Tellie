namespace Tellie.Core.Models;

/// <summary>How far the skip buttons and arrow keys jump, in seconds.</summary>
public static class SkipSteps
{
    public static readonly int[] Choices = { 5, 10, 15, 30, 60 };
    public const int Default = 10;

    /// <summary>A value from settings.json that was edited by hand, or is not one of the choices, becomes ten.</summary>
    public static int Clamp(int seconds) => Array.IndexOf(Choices, seconds) >= 0 ? seconds : Default;

    /// <summary>The step for catch-up or paused live TV: its own if one has been chosen, otherwise the films' step.</summary>
    public static int For(int own, int films) => Clamp(own == 0 ? films : own);
}
