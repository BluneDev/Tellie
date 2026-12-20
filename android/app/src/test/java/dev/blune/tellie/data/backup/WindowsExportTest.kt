package dev.blune.tellie.data.backup

import dev.blune.tellie.data.sync.decodeSnapshot
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/** A file written by Tellie for Windows ("Save a Backup for Android TV"): this app must read it, and keep its own settings. */
class WindowsExportTest {
    private val file = """
{
  "version": 1,
  "playlists": [
    {
      "name": "Main",
      "type": "XTREAM",
      "url": "http://host:80",
      "userAgent": null,
      "streamFormat": "HLS",
      "nameStrip": "UK:",
      "epgSources": [
        {
          "url": "http://epg/x.xml",
          "name": "X",
          "priority": 1,
          "offsetMinutes": 0
        }
      ],
      "categories": [
        {
          "kind": "LIVE",
          "remoteId": "5",
          "hidden": true,
          "sortOrder": 2,
          "pinned": true,
          "sortBy": "AZ",
          "parentalLock": false
        }
      ],
      "groups": [
        {
          "name": "Sport",
          "sortOrder": 1,
          "channels": [
            "a",
            "b"
          ],
          "placement": "TOP",
          "sortBy": "MANUAL"
        }
      ],
      "favourites": [
        {
          "kind": "LIVE",
          "remoteId": "a"
        },
        {
          "kind": "SERIES",
          "remoteId": "s1"
        }
      ],
      "categoryStrip": "",
      "progress": [
        {
          "kind": "MOVIE",
          "remoteId": "m1",
          "episode": "",
          "positionMs": 5000,
          "durationMs": 9000,
          "updatedAt": 77,
          "completed": false
        }
      ],
      "channelOrder": [
        {
          "category": "5",
          "channels": [
            "b",
            "a"
          ]
        }
      ],
      "contentOff": "MOVIE",
      "enabled": true,
      "channelNumbers": [
        {
          "channel": "a",
          "number": 101
        }
      ],
      "lockedChannels": [
        "l"
      ],
      "hiddenChannels": [
        "h"
      ],
      "channelEdits": [
        {
          "channel": "a",
          "name": "BBC",
          "offsetMinutes": 30,
          "logo": null
        }
      ],
      "merges": [
        {
          "member": "b",
          "head": "a"
        }
      ],
      "mergeOn": true,
      "catchUpOffsetMinutes": 0,
      "guideLinks": []
    },
    {
      "name": "List",
      "type": "M3U",
      "url": "http://h/get.php?username=~iptvu~\u0026password=~iptvp~",
      "userAgent": null,
      "streamFormat": "TS",
      "nameStrip": "",
      "epgSources": [],
      "categories": [],
      "groups": [],
      "favourites": [],
      "categoryStrip": "",
      "progress": [],
      "channelOrder": [],
      "contentOff": "",
      "enabled": true,
      "channelNumbers": [],
      "lockedChannels": [],
      "hiddenChannels": [],
      "channelEdits": [],
      "merges": [],
      "mergeOn": true,
      "catchUpOffsetMinutes": 0,
      "guideLinks": []
    }
  ],
  "settings": {},
  "keepSettings": true
}""".trimIndent()

    @Test fun theFileFromWindowsDecodes() {
        val b = decodeBackup(file)
        assertTrue(b.keepSettings)
        assertEquals(2, b.playlists.size)
        val main = b.playlists[0]
        assertEquals(listOf("XTREAM", "HLS", "UK:", "Movie".uppercase()), listOf(main.type, main.streamFormat, main.nameStrip, main.contentOff))
        assertEquals("AZ", main.categories[0].sortBy)
        assertEquals("TOP", main.groups[0].placement)
        assertEquals(listOf("LIVE", "SERIES"), main.favourites.map { it.kind })
        assertEquals(101, main.channelNumbers[0].number)
        assertEquals(listOf("b", "a"), main.channelOrder[0].channels)
        assertEquals("b", main.merges[0].member)
        assertEquals("M3U", b.playlists[1].type)
        assertTrue(b.playlists[1].url.contains("~iptvu~"))
    }

    @Test fun aSnapshotFromWindowsKeepsTheSettings() {
        val s = decodeSnapshot("""{"backup":$file,"logins":[{"username":"bob","password":"pw"},null],"keepSettings":true}""")
        assertTrue(s.keepSettings)
        assertEquals("bob", s.logins[0]?.username)
        assertEquals(2, s.backup.playlists.size)
    }
}
