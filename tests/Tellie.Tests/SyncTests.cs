using System.Security.Cryptography;
using System.Text;
using Tellie.Core.Backup;
using Tellie.Core.Sync;
using Xunit;

namespace Tellie.Tests;

public class SyncTests
{
    [Fact]
    public void Sealed_message_opens_with_the_same_key_and_not_another()
    {
        var key = SyncProtocol.NewKey();
        var sealedBytes = SyncProtocol.Seal(key, Encoding.UTF8.GetBytes("hello"));
        Assert.Equal("hello", Encoding.UTF8.GetString(SyncProtocol.Open(key, sealedBytes)));
        Assert.Equal(12 + 5 + 16, sealedBytes.Length);
        Assert.ThrowsAny<CryptographicException>(() => SyncProtocol.Open(SyncProtocol.NewKey(), sealedBytes));
        sealedBytes[14] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => SyncProtocol.Open(key, sealedBytes));
    }

    [Fact]
    public void Hash_is_lower_case_sha256_hex()
        => Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", SyncProtocol.Sha256Hex(Encoding.UTF8.GetBytes("hello")));

    [Fact]
    public void Ids_and_codes_have_the_shapes_the_other_app_expects()
    {
        Assert.Matches("^[0-9a-f]{24}$", SyncProtocol.NewFollowerId());
        Assert.Matches("^[0-9]{6}$", SyncProtocol.NewPairCode());
        Assert.Equal(32, SyncProtocol.NewKey().Length);
        Assert.Equal(64, SyncProtocol.ToHex(SyncProtocol.NewKey()).Length);
    }

    [Fact]
    public void Requests_are_matched_exactly()
    {
        var r = SyncProtocol.ParseRequest("POST /tellie/sync/v1/pair HTTP/1.1\r\nHost: x\r\nX-Code: 123456\r\nX-Name: My%20TV");
        Assert.NotNull(r);
        Assert.Equal(SyncPath.Pair, r!.Path);
        Assert.Equal("123456", r.Headers["x-code"]);
        Assert.Equal(SyncPath.Snapshot, SyncProtocol.ParseRequest("GET /tellie/sync/v1/snapshot HTTP/1.1\r\nX-Follower: a")!.Path);
        Assert.Null(SyncProtocol.ParseRequest("GET /tellie/sync/v1/pair HTTP/1.1"));       // wrong method
        Assert.Null(SyncProtocol.ParseRequest("GET /tellie/sync/v1/snapshot?x=1 HTTP/1.1")); // query string
        Assert.Null(SyncProtocol.ParseRequest("GET / HTTP/1.1"));
        Assert.Null(SyncProtocol.ParseRequest("nonsense"));
    }

    [Fact]
    public void A_name_is_one_short_printable_line()
    {
        Assert.Equal("Lounge TV", SyncProtocol.CleanName("  Lounge\r\n TV\u0007 ".Replace("\r\n ", " ")));
        Assert.Equal(40, SyncProtocol.CleanName(new string('a', 90)).Length);
        Assert.Equal("A box", SyncProtocol.CleanName("\n\t"));
    }

    [Fact]
    public void Pairing_takes_the_right_code_once_and_closes_after_five_wrong_guesses()
    {
        var p = new Pairing("tv", "123456");
        Assert.False(p.TryCode("000000"));
        Assert.True(p.TryCode("123456"));
        Assert.False(p.TryCode("123456"));

        var q = new Pairing("tv", "123456");
        for (var i = 0; i < SyncProtocol.PairTries; i++) Assert.False(q.TryCode("111111"));
        Assert.False(q.IsOpen);
        Assert.False(q.TryCode("123456"));
    }

    [Fact]
    public void Pairing_closes_after_two_minutes()
    {
        long now = 1000;
        var p = new Pairing("tv", "123456", () => now);
        now += SyncProtocol.PairMs - 1;
        Assert.True(p.IsOpen);
        now += 1;
        Assert.False(p.TryCode("123456"));
    }

    private static BackupFile SampleFile()
    {
        var file = new BackupFile();
        file.Playlists.Add(new BPlaylist
        {
            Name = "Main", Type = "Xtream", Url = "http://host:80", StreamFormat = "Hls", NameStrip = "UK:", ContentOff = "Movie,Series",
            Categories = { new BCategory("Live", "5", true, 2, true, "Az", false) },
            Groups = { new BGroup("Sport", 1, new List<string> { "a", "b" }, "Top", "Manual") },
            Favourites = { new BFavourite("Live", "a"), new BFavourite("Movie", "m1") },
            Progress = { new BProgress("Movie", "m1", "", 5000, 9000, 77, false) },
            HiddenChannels = { "h" }, LockedChannels = { "l" },
            ChannelEdits = { new BChannelEdit("a", "BBC", 30, "http://x/logo.png") },
            ChannelNumbers = { new BChannelNumber("a", 101) },
            ChannelOrder = { new BChannelOrder("5", new List<string> { "b", "a" }) },
            Merges = { new BMerge("b", "a") },
            EpgSources = { new BEpgSource("http://epg/x.xml", "X", 1, 0) },
        });
        file.Playlists.Add(new BPlaylist { Name = "List", Type = "M3u", Url = "http://h/get.php?username=~iptvu~&password=~iptvp~" });
        file.Playlists.Add(new BPlaylist { Name = "Home server", Type = "Jellyfin", Url = "http://jf" });
        file.Playlists.Add(new BPlaylist { Name = "Portal", Type = "Stalker", Url = "http://portal/c/" });
        return file;
    }

    [Fact]
    public void Windows_playlists_go_to_Android_in_its_own_spelling_with_their_logins()
    {
        var skipped = new List<string>();
        var snap = SyncConverter.ToAndroid(SampleFile(), new (string?, string?)[] { ("bob", "pw"), ("amy", "p2"), (null, null), ("00:1A:79:00:00:01", null) }, skipped);
        Assert.Equal(new[] { "Home server" }, skipped);
        Assert.Equal(3, snap.Backup.Playlists.Count);
        Assert.Equal(3, snap.Logins.Count);
        var main = snap.Backup.Playlists[0];
        Assert.Equal("XTREAM", main.Type); Assert.Equal("HLS", main.StreamFormat); Assert.Equal("MOVIE,SERIES", main.ContentOff);
        Assert.Equal("LIVE", main.Categories[0].Kind); Assert.Equal("AZ", main.Categories[0].SortBy);
        Assert.Equal("TOP", main.Groups[0].Placement); Assert.Equal("MANUAL", main.Groups[0].SortBy);
        Assert.Equal("MOVIE", main.Favourites[1].Kind); Assert.Equal("MOVIE", main.Progress[0].Kind);
        Assert.Equal("M3U", snap.Backup.Playlists[1].Type);
        Assert.Equal("STALKER", snap.Backup.Playlists[2].Type);
        Assert.Equal(new WLogin("bob", "pw"), snap.Logins[0]);
        Assert.Equal(new WLogin("amy", "p2"), snap.Logins[1]);
        Assert.Equal(new WLogin("00:1A:79:00:00:01", ""), snap.Logins[2]); // the skipped Jellyfin did not shift the logins
        Assert.True(snap.KeepSettings);
    }

    [Fact]
    public void The_snapshot_has_every_key_Android_requires_and_no_login_in_the_playlist()
    {
        var snap = SyncConverter.ToAndroid(SampleFile(), new (string?, string?)[] { ("bob", "pw"), (null, null), (null, null), (null, null) });
        var json = snap.Encode();
        foreach (var key in new[] { "\"backup\"", "\"playlists\"", "\"userAgent\":null", "\"streamFormat\"", "\"nameStrip\"", "\"epgSources\"", "\"categories\"", "\"groups\"",
                                    "\"favourites\"", "\"settings\":{}", "\"logins\"", "\"keepSettings\":true", "\"remoteId\"", "\"sortOrder\"", "\"offsetMinutes\"" })
            Assert.Contains(key, json);
        Assert.DoesNotContain("pw", json.Replace("\"password\":\"pw\"", ""));
        Assert.DoesNotContain("\"Name\"", json);
    }

    [Fact]
    public void An_Android_snapshot_comes_back_as_Windows_playlists_with_logins_and_names_what_it_cannot_use()
    {
        const string android = """
        {"backup":{"version":1,"playlists":[
          {"name":"Main","type":"XTREAM","url":"http://host:80","userAgent":null,"streamFormat":"TS","nameStrip":"","epgSources":[{"url":null,"name":"own","priority":0,"offsetMinutes":0},{"url":"http://e/x.xml","name":"X","priority":1,"offsetMinutes":60}],
           "categories":[{"kind":"LIVE","remoteId":"1","hidden":false,"sortOrder":0,"pinned":true,"sortBy":"PLAYLIST","parentalLock":true}],
           "groups":[{"name":"G","sortOrder":0,"channels":["x"],"placement":"BOTTOM","sortBy":null}],
           "favourites":[{"kind":"SERIES","remoteId":"s"}],"contentOff":"MOVIE","guideLinks":[{"channel":"x","source":"own:0","xmltvId":"a"}],"somethingNew":1},
          {"name":"Plex","type":"PLEX","url":"http://plex","userAgent":null,"streamFormat":"TS","nameStrip":"","epgSources":[],"categories":[],"groups":[],"favourites":[]},
          {"name":"List","type":"M3U","url":"http://h/get.php?username=~iptvu~&password=~iptvp~","userAgent":"VLC","streamFormat":"HLS","nameStrip":"","epgSources":[],"categories":[],"groups":[],"favourites":[]}
        ],"settings":{"theme":"RED","confirmExit":true}},
         "logins":[{"username":"bob","password":"pw"},null,{"username":"amy","password":"p2"}],"active":0}
        """;
        var got = SyncConverter.FromAndroid(WSnapshot.Decode(android));
        Assert.Equal(new[] { "Plex" }, got.Skipped);
        Assert.Equal(2, got.Playlists.Count);
        var main = got.Playlists[0];
        Assert.Equal(("bob", "pw"), (main.Username, main.Password));
        Assert.Equal("Xtream", main.Playlist.Type); Assert.Equal("Ts", main.Playlist.StreamFormat); Assert.Equal("Movie", main.Playlist.ContentOff);
        Assert.Single(main.Playlist.EpgSources); // the playlist's own guide is rebuilt from the login
        Assert.Equal("Live", main.Playlist.Categories[0].Kind); Assert.Equal("Playlist", main.Playlist.Categories[0].SortBy); Assert.True(main.Playlist.Categories[0].ParentalLock);
        Assert.Equal("Bottom", main.Playlist.Groups[0].Placement);
        Assert.Equal("Series", main.Playlist.Favourites[0].Kind);
        var list = got.Playlists[1];
        Assert.Equal(("amy", "p2"), (list.Username, list.Password)); // the skipped Plex did not shift the logins
        Assert.Equal("M3u", list.Playlist.Type); Assert.Equal("Hls", list.Playlist.StreamFormat); Assert.Equal("VLC", list.Playlist.UserAgent);
    }

    [Fact]
    public void A_playlist_survives_Windows_to_Android_and_back()
    {
        var original = SampleFile();
        var snap = SyncConverter.ToAndroid(original, new (string?, string?)[] { ("bob", "pw"), ("amy", "p2"), (null, null), ("mac", null) });
        var back = SyncConverter.FromAndroid(WSnapshot.Decode(snap.Encode()));
        var a = original.Playlists[0]; var b = back.Playlists[0].Playlist;
        Assert.Equal(BackupFile.Encode(new BackupFile { Playlists = { a } }), BackupFile.Encode(new BackupFile { Playlists = { b } }));
        Assert.Equal(3, back.Playlists.Count);
    }
}

public class AndroidBackupFileTests
{
    [Fact]
    public void The_Android_backup_file_has_the_shape_Android_reads_and_no_logins_or_settings()
    {
        var file = new Tellie.Core.Backup.BackupFile();
        file.Playlists.Add(new Tellie.Core.Backup.BPlaylist { Name = "Main", Type = "Xtream", Url = "http://host:80", StreamFormat = "Ts" });
        file.Playlists.Add(new Tellie.Core.Backup.BPlaylist { Name = "Home", Type = "Jellyfin", Url = "http://jf" });
        var skipped = new List<string>();
        var json = Tellie.Core.Sync.SyncConverter.ToAndroidBackupJson(file, skipped);
        Assert.Equal(new[] { "Home" }, skipped);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.True(root.GetProperty("keepSettings").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Object, root.GetProperty("settings").ValueKind);
        Assert.Equal("XTREAM", root.GetProperty("playlists")[0].GetProperty("type").GetString());
        Assert.False(root.TryGetProperty("logins", out _));
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }
}

public class AndroidBackupRestoreTests
{
    private const string AndroidFile = """
    {"version":1,"playlists":[
      {"name":"Main","type":"XTREAM","url":"http://host:80","userAgent":null,"streamFormat":"HLS","nameStrip":"UK:","epgSources":[],"categories":[],"groups":[],"favourites":[{"kind":"LIVE","remoteId":"7"}]},
      {"name":"Movies box","type":"PLEX","url":"http://plex","userAgent":null,"streamFormat":"TS","nameStrip":"","epgSources":[],"categories":[],"groups":[],"favourites":[]}
    ],"settings":{"theme":"RED","confirmExit":true,"guideRows":9}}
    """;

    [Fact]
    public void An_Android_file_is_recognised_and_a_Windows_one_is_not()
    {
        Assert.True(Tellie.Core.Sync.SyncConverter.IsAndroidBackup(AndroidFile));
        var windows = Tellie.Core.Backup.BackupFile.Encode(new Tellie.Core.Backup.BackupFile { Playlists = { new Tellie.Core.Backup.BPlaylist { Name = "A", Type = "Xtream", Url = "http://h" } } });
        Assert.False(Tellie.Core.Sync.SyncConverter.IsAndroidBackup(windows));
        Assert.False(Tellie.Core.Sync.SyncConverter.IsAndroidBackup("not json"));
        Assert.False(Tellie.Core.Sync.SyncConverter.IsAndroidBackup("{}"));
    }

    [Fact]
    public void An_Android_file_gives_Windows_playlists_without_logins_and_names_what_cannot_come()
    {
        var got = Tellie.Core.Sync.SyncConverter.FromAndroidBackup(AndroidFile);
        Assert.Equal(new[] { "Movies box" }, got.Skipped);
        var p = Assert.Single(got.Playlists);
        Assert.Null(p.Username);
        Assert.Equal(("Xtream", "Hls", "UK:"), (p.Playlist.Type, p.Playlist.StreamFormat, p.Playlist.NameStrip));
        Assert.Equal(new Tellie.Core.Backup.BFavourite("Live", "7"), p.Playlist.Favourites[0]);
        Assert.True(p.Playlist.NeedsLogin); // so the restore asks for it
    }

    [Fact]
    public void A_newer_Android_file_is_refused()
        => Assert.Throws<Tellie.Core.Backup.BackupException>(() => Tellie.Core.Sync.SyncConverter.FromAndroidBackup("""{"version":2,"playlists":[],"settings":{}}"""));
}
