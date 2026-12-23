namespace Tellie.Core.Vod;

/// <summary>Someone in a film. <paramref name="Role"/> and <paramref name="Photo"/> come only from TMDB.</summary>
public sealed record CastMember(string Name, string? Role = null, string? Photo = null);
