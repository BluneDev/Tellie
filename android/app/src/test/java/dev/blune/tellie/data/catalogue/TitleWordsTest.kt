package dev.blune.tellie.data.catalogue

import org.junit.Assert.assertEquals
import org.junit.Test

/** Words to remove come out of film and series titles wherever they are, as on Windows (ChannelRules.CleanTitle). */
class TitleWordsTest {
    private fun clean(title: String, list: String) = cleanTitle(title, parseStripList(list))

    @Test
    fun aWordInTheMiddleComesOut() = assertEquals("Dune (2024)", clean("Dune MULTI (2024)", "multi"))

    @Test
    fun wordsAtEitherEndStillComeOut() = assertEquals("Dune", clean("EN - Dune [4K]", "EN -, [4K]"))

    @Test
    fun onlyWholeWords() = assertEquals("Citizen - Kane", clean("Citizen - Kane", "EN -"))

    @Test
    fun aTitleThatWouldBeEmptyIsKept() = assertEquals("MULTI", clean("MULTI", "MULTI"))

    @Test
    fun aRenameStillApplies() = assertEquals("Dune 4K", clean("Dune 3840P", "3840P=4K"))

    @Test
    fun aTitleWithNoneOfTheWordsIsUnchanged() = assertEquals("Alien:  Romulus -", clean("Alien:  Romulus -", "MULTI"))
}
