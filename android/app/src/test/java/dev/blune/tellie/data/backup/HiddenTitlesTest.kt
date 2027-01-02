package dev.blune.tellie.data.backup

import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import dev.blune.tellie.data.db.AppDatabase
import dev.blune.tellie.data.db.ProviderEntity
import dev.blune.tellie.data.db.ProviderType
import dev.blune.tellie.data.db.inMemoryDb
import dev.blune.tellie.data.model.Category
import dev.blune.tellie.data.model.Kind
import dev.blune.tellie.data.model.Movie
import dev.blune.tellie.data.model.Series
import dev.blune.tellie.data.model.StreamFormat
import dev.blune.tellie.data.repo.CatalogueSync
import dev.blune.tellie.data.repo.FakeSource
import dev.blune.tellie.data.repo.ProviderRepository
import dev.blune.tellie.data.settings.SettingsRepository
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Films and series hidden one by one. */
@RunWith(RobolectricTestRunner::class)
class HiddenTitlesTest {
    @get:Rule val tmp = TemporaryFolder()
    private val dbs = mutableListOf<AppDatabase>()

    @After fun tearDown() { dbs.forEach { it.close() } }

    private val catalogue = FakeSource(
        vodCats = listOf(Category("m", "Films", Kind.MOVIE)),
        movieList = listOf(Movie("m1", "m", "Keeper", null, null, null, "http://h/m1.mp4"), Movie("m2", "m", "Rubbish", null, null, null, "http://h/m2.mp4")),
        seriesCats = listOf(Category("s", "Shows", Kind.SERIES)),
        seriesList = listOf(Series("s1", "s", "Good Show", null, null, null), Series("s2", "s", "Bad Show", null, null, null)),
    )

    private class Env(val db: AppDatabase, val providers: ProviderRepository, val backup: BackupRepository, var id: Long = 0)

    private suspend fun TestScope.env(): Env {
        val db = inMemoryDb().also { dbs += it }
        val prefs = PreferenceDataStoreFactory.create(scope = backgroundScope) { java.io.File(tmp.newFolder(), "s.preferences_pb") }
        val providers = ProviderRepository(db, CatalogueSync(db), { catalogue }, prefs)
        val env = Env(db, providers, BackupRepository(db, SettingsRepository(prefs), providers))
        env.id = providers.add(ProviderEntity(name = "P", type = ProviderType.XTREAM, url = "http://h", username = "u", password = "p",
            userAgent = null, streamFormat = StreamFormat.TS, epgOverrideUrls = emptyList(), lastSync = null))
        providers.syncNow(env.id)
        return env
    }

    private suspend fun Env.category(kind: Kind) = db.categoryDao().allKinds(id).single { it.kind == kind }.id
    private suspend fun Env.films() = db.movieDao().inCategory(category(Kind.MOVIE), 50, "AZ").map { it.name }
    private suspend fun Env.shows() = db.seriesDao().inCategory(category(Kind.SERIES), 50, "AZ").map { it.name }

    private suspend fun Env.hideTheBadOnes() {
        db.movieDao().setHidden(db.movieDao().byProvider(id).single { it.name == "Rubbish" }.id, true)
        db.seriesDao().setHidden(db.seriesDao().byProvider(id).single { it.name == "Bad Show" }.id, true)
    }

    @Test fun aHiddenTitleLeavesItsCategoryCountsSearchAndTmdb() = runTest {
        val e = env().apply { hideTheBadOnes() }
        assertEquals(listOf("Keeper"), e.films())
        assertEquals(listOf("Good Show"), e.shows())
        assertEquals(listOf(1), e.db.movieDao().counts(e.id).map { it.n })
        assertEquals(listOf("Keeper"), e.db.movieDao().inCategories(listOf(e.category(Kind.MOVIE)), 50, "AZ").map { it.name })
        assertEquals(listOf("Keeper"), e.db.movieDao().searchable(e.id).map { it.name })
        assertEquals(listOf("Good Show"), e.db.seriesDao().searchable(e.id).map { it.name })
        assertEquals(listOf("Keeper"), e.db.tmdbDao().films(listOf(e.id)).map { it.name })
        assertEquals(listOf("Rubbish"), e.db.movieDao().observeHidden(e.id).first().map { it.name })
        assertEquals(listOf("Bad Show"), e.db.seriesDao().observeHidden(e.id).first().map { it.name })
    }

    @Test fun itStaysHiddenWhenThePlaylistIsDownloadedAgain() = runTest {
        val e = env().apply { hideTheBadOnes() }
        e.providers.syncNow(e.id)
        assertEquals(listOf("Keeper"), e.films())
        assertEquals(listOf("Good Show"), e.shows())
    }

    @Test fun aBackupCarriesWhatIsHidden() = runTest {
        val a = env().apply { hideTheBadOnes() }
        val file = decodeBackup(encodeBackup(a.backup.create()))
        val b = env()
        b.backup.restore(file, mapOf(0 to ("u" to "p")), { false }, { it.message.orEmpty() })
        assertEquals(listOf("Keeper"), b.films())
        assertEquals(listOf("Good Show"), b.shows())
    }

    @Test fun aMasterWithNoListLeavesWhatIsHiddenAndAnEmptyListShowsAll() = runTest {
        val a = env()
        val whole = a.backup.create()
        val b = env().apply { hideTheBadOnes() }
        suspend fun mirror(hidden: List<BFavourite>?) = b.backup.mirror(
            dev.blune.tellie.data.sync.SyncSnapshot(whole.copy(playlists = whole.playlists.map { it.copy(hiddenTitles = hidden) }),
                listOf(dev.blune.tellie.data.sync.SLogin("u", "p")), null)) {}

        mirror(null) // a box that has not heard of hiding titles
        assertEquals(listOf("Keeper"), b.films())
        mirror(emptyList())
        assertEquals(listOf("Keeper", "Rubbish"), b.films())
    }
}
