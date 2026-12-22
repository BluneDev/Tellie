package dev.blune.tellie.data.source

import dev.blune.tellie.R
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.put
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.time.Instant
import java.time.OffsetDateTime

/** A typed Dispatcharr address cut back to scheme://host[:port]: a pasted output link, a trailing slash or no scheme. */
fun dispatcharrBase(address: String): String {
    val a = address.trim().let { if ("://" in it) it else "http://$it" }
    val u = a.toHttpUrlOrNull() ?: return a.trimEnd('/')
    return u.newBuilder().encodedPath("/").query(null).fragment(null).build().toString().trimEnd('/')
}

/** Dispatcharr: channels and guide from the server's own M3U and XMLTV outputs, which need no login. */
class DispatcharrSource(
    server: String,
    http: OkHttpClient,
    userAgent: String?,
    private val base: String = dispatcharrBase(server),
    private val m3u: M3uSource = M3uSource("$base/output/m3u", listOf("$base/output/epg"), http, userAgent),
) : PlaylistSource by m3u {

    /** A 403 from the outputs is Dispatcharr's network access setting refusing this box. */
    private suspend fun <T> output(f: suspend () -> T): T = try { f() } catch (e: UiIOException) {
        if (e.resId == R.string.set_b_m3u_request_failed && e.args.firstOrNull() == 403)
            throw UiIOException("Dispatcharr output: HTTP 403", R.string.v13_dis_blocked)
        throw e
    }

    override suspend fun liveCategories() = output { m3u.liveCategories() }
    override suspend fun liveChannels() = output { m3u.liveChannels() }
    override suspend fun vodCategories() = output { m3u.vodCategories() }
    override suspend fun movies() = output { m3u.movies() }
    override suspend fun seriesCategories() = output { m3u.seriesCategories() }
    override suspend fun series() = output { m3u.series() }
}

/** What a Dispatcharr API key may do: [OK] = record on the server. */
enum class DispatcharrAccess { OK, KEY_REFUSED, NO_RECORDINGS, UNREACHABLE }

/** A recording on the Dispatcharr server; times in epoch ms. */
data class ServerRecording(val id: Int, val channelId: Int, val start: Long, val end: Long, val status: String?,
                           val title: String?, val description: String?, val channelName: String?)

/** A channel as the API knows it: [tvgId] is its guide id (the M3U output may number channels instead). */
data class DispatcharrChannel(val id: Int, val tvgId: String?)

/** Any answer from the API that is not a success. */
class DispatcharrHttp(val code: Int) : IOException("Dispatcharr API: HTTP $code")

/**
 * Dispatcharr's REST API, for recordings only. The key goes in a header, never an address or a log, and redirects are not
 * followed so that it cannot be passed on.
 */
class DispatcharrApi(server: String, private val key: String, http: OkHttpClient, private val json: Json) {
    val base = dispatcharrBase(server)
    private val http = http.newBuilder().followRedirects(false).followSslRedirects(false).build()

    fun fileUrl(id: Int) = "$base/api/channels/recordings/$id/file/"
    val headers get() = mapOf("X-API-Key" to key)

    private suspend fun call(method: String, url: String, body: JsonObject? = null): JsonElement? = withContext(Dispatchers.IO) {
        val full = if (url.startsWith("$base/")) url else "$base/api/$url"
        val req = Request.Builder().url(full.toHttpUrl()).header("X-API-Key", key).header("Accept", "application/json")
            .method(method, body?.toString()?.toRequestBody("application/json".toMediaType())).build()
        http.newCall(req).execute().use { resp ->
            if (!resp.isSuccessful) throw DispatcharrHttp(resp.code)
            resp.body?.string()?.takeIf { it.isNotBlank() }?.let {
                try { json.parseToJsonElement(it) } catch (e: kotlinx.serialization.SerializationException) { throw IOException("Dispatcharr API: not JSON", e) }
            }
        }
    }

    /** A list answer, plain or in pages. A "next" page on another host is not followed: the key would go with it. */
    private suspend fun list(path: String): List<JsonObject> {
        val all = ArrayList<JsonElement>()
        var next: String? = path
        var pages = 0
        while (next != null && pages++ < 200) {
            val answer = call("GET", next)
            next = null
            if (answer is JsonArray) all.addAll(answer)
            else if (answer is JsonObject) {
                (answer["results"] as? JsonArray)?.let { all.addAll(it) }
                next = answer.str("next")?.takeIf { it.startsWith("$base/") }
            }
        }
        return all.filterIsInstance<JsonObject>()
    }

    private fun JsonObject.str(k: String) = (get(k) as? JsonPrimitive)?.contentOrNull
    private fun JsonObject.int(k: String) = (get(k) as? JsonPrimitive)?.intOrNull
    private fun time(s: String?) = s?.let { runCatching { OffsetDateTime.parse(it).toInstant().toEpochMilli() }.getOrNull() }

    suspend fun check(): DispatcharrAccess = try {
        call("GET", "accounts/users/me/")
        try { call("GET", "channels/recordings/"); DispatcharrAccess.OK }
        catch (e: DispatcharrHttp) { if (e.code == 403 || e.code == 401) DispatcharrAccess.NO_RECORDINGS else throw e }
    } catch (e: DispatcharrHttp) {
        if (e.code == 401 || e.code == 403) DispatcharrAccess.KEY_REFUSED else DispatcharrAccess.UNREACHABLE
    } catch (e: IOException) { DispatcharrAccess.UNREACHABLE } catch (e: IllegalArgumentException) { DispatcharrAccess.UNREACHABLE }

    /** Channel uuid (the last part of its stream link) to the API's channel. */
    suspend fun channels(): Map<String, DispatcharrChannel> = list("channels/channels/")
        .mapNotNull { c -> c.str("uuid")?.let { u -> c.int("id")?.let { u to DispatcharrChannel(it, c.str("tvg_id")) } } }.toMap()

    suspend fun record(channelId: Int, start: Long, end: Long): Int = (call("POST", "channels/recordings/", buildJsonObject {
        put("channel", channelId); put("start_time", Instant.ofEpochMilli(start).toString()); put("end_time", Instant.ofEpochMilli(end).toString())
    }) as? JsonObject)?.int("id") ?: throw IOException("Dispatcharr API: no recording id")

    suspend fun recordings(): List<ServerRecording> = list("channels/recordings/").mapNotNull { r ->
        val custom = r["custom_properties"] as? JsonObject
        val programme = custom?.get("program") as? JsonObject
        ServerRecording(r.int("id") ?: return@mapNotNull null, r.int("channel") ?: return@mapNotNull null,
            time(r.str("start_time")) ?: return@mapNotNull null, time(r.str("end_time")) ?: return@mapNotNull null,
            custom?.str("status"), programme?.str("title"), programme?.str("description"),
            (custom?.get("channel") as? JsonObject)?.str("name") ?: custom?.str("channel_name"))
    }

    suspend fun delete(id: Int) { call("DELETE", "channels/recordings/$id/") }

    /** Ends a running recording early; the server keeps what it saved. */
    suspend fun stop(id: Int) { call("POST", "channels/recordings/$id/stop/", buildJsonObject { }) }

    suspend fun seriesRule(tvgId: String, title: String, channelId: Int) {
        call("POST", "channels/series-rules/", buildJsonObject {
            put("tvg_id", tvgId); put("title", title); put("title_mode", "exact"); put("mode", "all"); put("channel_id", channelId)
        })
        call("POST", "channels/series-rules/evaluate/", buildJsonObject { })
    }

    suspend fun removeSeriesRule(tvgId: String, title: String) {
        val url = "$base/api/channels/series-rules/".toHttpUrl().newBuilder().addQueryParameter("tvg_id", tvgId).addQueryParameter("title", title).build()
        call("DELETE", url.toString())
    }
}
