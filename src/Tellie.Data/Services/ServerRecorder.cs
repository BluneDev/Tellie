using System.Collections.Concurrent;
using Tellie.Core.Dispatcharr;
using Tellie.Core.Models;
using Tellie.Core.Recording;

namespace Tellie.Data.Services;

/// <summary>The server was asked and could not do it: the message is shown, and nothing is recorded here instead.</summary>
public sealed class ServerRecordException(string message) : Exception(message);

/// <summary>
/// Recordings of a Dispatcharr playlist that has an API key are made by the Dispatcharr server. Each one is mirrored by a
/// <see cref="Recording"/> with a <see cref="Recording.ServerId"/>, which nothing on this computer records or arms.
/// </summary>
public sealed class ServerRecorder(RecordingRepository recordings, ProviderRepository providers, CatalogueRepository cat,
    Func<Provider, DispatcharrClient>? api = null, Func<DateTimeOffset>? clock = null)
{
    public const string Gone = "That recording is no longer on the server.";

    private readonly Func<Provider, DispatcharrClient> _api = api ?? (p => new DispatcharrClient(DispatcharrClient.NoRedirects, p.Url, p.Password!));
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    /// <summary>By playlist, the key the server would not take for recordings: its channels record here until the key changes.</summary>
    private readonly ConcurrentDictionary<long, string> _refused = new();
    private readonly ConcurrentDictionary<long, Dictionary<string, DispatcharrChannel>> _channels = new();
    /// <summary>One change at a time, so that a sync cannot add the mirror of a recording that is just being made.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    public static bool Keyed(Provider p) => p.Type == ProviderType.Dispatcharr && !string.IsNullOrWhiteSpace(p.Password);

    private async Task<Provider?> ServingAsync(long providerId) =>
        await providers.GetAsync(providerId).ConfigureAwait(false) is { } p && Keyed(p) && !(_refused.TryGetValue(p.Id, out var no) && no == p.Password) ? p : null;

    public async Task<bool> ServesAsync(long providerId) => await ServingAsync(providerId).ConfigureAwait(false) != null;

    /// <summary>Has the server record it and saves the mirror. False: this computer is to do it.</summary>
    public async Task<bool> RecordAsync(Recording r, Channel ch)
    {
        if (await ServingAsync(ch.ProviderId).ConfigureAwait(false) is not { } p) return false;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var client = _api(p);
            var id = 0;
            var took = await OnServerAsync(p, async () => id = await client.RecordAsync((await ChannelAsync(p, client, ch)).Id, r.ScheduledStart, r.ScheduledEnd)).ConfigureAwait(false);
            if (!took) return false;
            var now = _clock().ToUnixTimeMilliseconds();
            r.ServerId = id; r.Location = client.FileUrl(id); r.StreamUrl = null;
            r.Status = r.ScheduledStart <= now ? RecStatus.Recording : RecStatus.Scheduled;
            r.ActualStart = r.Status == RecStatus.Recording ? r.ScheduledStart : null;
            await recordings.SaveAsync(r).ConfigureAwait(false);
            return true;
        }
        finally { _gate.Release(); }
    }

    /// <summary>A series picked on such a channel becomes the server's own series rule. False: the rule stays here.</summary>
    public async Task<bool> SeriesRuleAsync(Channel ch, string title)
    {
        if (await ServingAsync(ch.ProviderId).ConfigureAwait(false) is not { } p) return false;
        var client = _api(p);
        return await OnServerAsync(p, async () =>
        {
            var c = await ChannelAsync(p, client, ch);
            await client.SeriesRuleAsync(c.TvgId ?? ch.TvgId ?? "", title, c.Id);
        }).ConfigureAwait(false);
    }

    public async Task RemoveSeriesRuleAsync(Channel ch, string title)
    {
        if (await ServingAsync(ch.ProviderId).ConfigureAwait(false) is not { } p) return;
        var client = _api(p);
        await OnServerAsync(p, async () => await client.RemoveSeriesRuleAsync((await ChannelAsync(p, client, ch)).TvgId ?? ch.TvgId ?? "", title)).ConfigureAwait(false);
    }

    /// <summary>A running recording is ended on the server and keeps what it saved.</summary>
    public async Task StopAsync(Recording r)
    {
        if (r.ServerId is not { } sid || await providers.GetAsync(r.ProviderId).ConfigureAwait(false) is not { } p || !Keyed(p)) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            try { await _api(p).StopAsync(sid).ConfigureAwait(false); }
            catch (DispatcharrException e) when (e.Code != 409) { throw Refusal(e); } // 409: it had already ended
            catch (DispatcharrException) { }
            catch (Exception e) when (DispatcharrClient.Unreachable(e)) { throw NotReached(); }
            r.Status = RecStatus.Stopped; r.ActualEnd = _clock().ToUnixTimeMilliseconds();
            await recordings.SaveAsync(r).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Cancel or delete: gone on the server, then here. If the server cannot, the row stays and the reason is thrown.</summary>
    public async Task RemoveAsync(Recording r)
    {
        if (r.ServerId is not { } sid) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await providers.GetAsync(r.ProviderId).ConfigureAwait(false) is { } p && Keyed(p))
            {
                try { await _api(p).DeleteAsync(sid).ConfigureAwait(false); }
                catch (DispatcharrException e) when (e.Code != 404) { throw Refusal(e); }
                catch (DispatcharrException) { }
                catch (Exception e) when (DispatcharrClient.Unreachable(e)) { throw NotReached(); }
            }
            await recordings.DeleteAsync(r.Id).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Makes every mirror match its server again. True when something changed. Those of deleted playlists go.</summary>
    public async Task<bool> SyncAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var all = await providers.ListAsync().ConfigureAwait(false);
            var mirrors = (await recordings.ListAsync().ConfigureAwait(false)).Where(r => r.ServerId != null).ToList();
            var changed = false;
            // No playlist, or no key: the mirrors go. Nothing is deleted on a server.
            foreach (var r in mirrors.Where(r => !all.Any(p => p.Id == r.ProviderId && Keyed(p))))
            {
                await recordings.DeleteAsync(r.Id).ConfigureAwait(false);
                changed = true;
            }
            foreach (var p in all.Where(p => Keyed(p) && p.Enabled))
                changed |= await SyncPlaylistAsync(p, mirrors.Where(r => r.ProviderId == p.Id).ToList()).ConfigureAwait(false);
            return changed;
        }
        finally { _gate.Release(); }
    }

    /// <summary>A server out of reach, or one that refuses, leaves the mirrors as they were.</summary>
    private async Task<bool> SyncPlaylistAsync(Provider p, List<Recording> mirrors)
    {
        var client = _api(p);
        List<ServerRecording> listed;
        Dictionary<int, string> uuids;
        try
        {
            listed = await client.RecordingsAsync().ConfigureAwait(false);
            if (!_channels.TryGetValue(p.Id, out var known) || listed.Any(s => known.Values.All(c => c.Id != s.ChannelId)))
                _channels[p.Id] = known = await client.ChannelsAsync().ConfigureAwait(false);
            uuids = known.GroupBy(k => k.Value.Id).ToDictionary(g => g.Key, g => g.First().Key);
        }
        catch (Exception e) when (e is DispatcharrException || DispatcharrClient.Unreachable(e)) { return false; }

        var mine = (await cat.GetAllChannelsAsync(p.Id).ConfigureAwait(false)).GroupBy(c => Uuid(c.StreamUrl), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byId = mirrors.GroupBy(r => r.ServerId!.Value).ToDictionary(g => g.Key, g => g.First());
        var now = _clock().ToUnixTimeMilliseconds();
        var kept = new HashSet<int>();
        var changed = false;
        foreach (var s in listed)
        {
            if (DispatcharrClient.StatusOf(s.Status, s.End, now) is not var (status, reason)) continue;
            kept.Add(s.Id);
            var old = byId.GetValueOrDefault(s.Id);
            var ch = uuids.TryGetValue(s.ChannelId, out var u) ? mine.GetValueOrDefault(u) : null;
            var r = old ?? new Recording
            {
                // Made in Dispatcharr's own page, or by one of its series rules (which use the programme's own times).
                ProviderId = p.Id, ChannelId = ch?.Id, ChannelName = ch?.DisplayName ?? s.ChannelName ?? p.Name, ChannelLogo = ch?.DisplayLogo,
                Title = s.Title ?? "Recording", Description = s.Description, ProgrammeStart = s.Start, ServerId = s.Id,
            };
            var actual = status == RecStatus.Scheduled ? (long?)null : old?.ActualStart ?? s.Start;
            if (old != null && old.ScheduledStart == s.Start && old.ScheduledEnd == s.End && old.Status == status && old.StatusReason == reason && old.ActualStart == actual) continue;
            r.ScheduledStart = s.Start; r.ScheduledEnd = s.End; r.Status = status; r.StatusReason = reason; r.ActualStart = actual; r.Location = client.FileUrl(s.Id);
            await recordings.SaveAsync(r).ConfigureAwait(false);
            changed = true;
        }
        foreach (var r in mirrors.Where(r => !kept.Contains(r.ServerId!.Value) && r.StatusReason != Gone))
        {
            r.Status = RecStatus.Stopped; r.StatusReason = Gone; r.Location = null;
            await recordings.SaveAsync(r).ConfigureAwait(false);
            changed = true;
        }
        return changed;
    }

    /// <summary>A Dispatcharr stream link ends in the channel's uuid.</summary>
    private static string Uuid(string streamUrl)
    {
        var path = streamUrl.Split('?')[0].TrimEnd('/');
        return path[(path.LastIndexOf('/') + 1)..];
    }

    private async Task<DispatcharrChannel> ChannelAsync(Provider p, DispatcharrClient client, Channel ch)
    {
        var uuid = Uuid(ch.StreamUrl);
        if (_channels.TryGetValue(p.Id, out var known) && known.TryGetValue(uuid, out var have)) return have;
        _channels[p.Id] = known = await client.ChannelsAsync().ConfigureAwait(false);
        return known.TryGetValue(uuid, out var found) ? found : throw new ServerRecordException("The Dispatcharr server no longer has that channel. Update the playlist.");
    }

    /// <summary>False when the server would not take the key, which leaves the job to this computer.</summary>
    private async Task<bool> OnServerAsync(Provider p, Func<Task> call)
    {
        try { await call().ConfigureAwait(false); return true; }
        catch (DispatcharrException e) when (e.Code is 401 or 403) { _refused[p.Id] = p.Password!; return false; }
        catch (DispatcharrException e) { throw Refusal(e); }
        catch (Exception e) when (DispatcharrClient.Unreachable(e)) { throw NotReached(); }
    }

    private static ServerRecordException Refusal(DispatcharrException e) => e.Code switch
    {
        401 => new("The Dispatcharr server refused the API key."),
        403 => new("This Dispatcharr user is not allowed to manage recordings."),
        _ => new($"The Dispatcharr server could not do that ({e.Code})."),
    };

    private static ServerRecordException NotReached() => new("Cannot reach the Dispatcharr server.");
}
