package dev.blune.tellie.recording

import dev.blune.tellie.data.repo.GuideProgramme
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RecordingRulesTest {
    private fun show(title: String, start: Long, desc: String? = null) = GuideProgramme(title, desc, null, start, start + 10)

    @Test fun a_series_rule_takes_each_later_showing_on_its_channel() {
        val rule = RecordingRule(false, "Café  Show", channelId = 1)
        val plan = planNew(listOf(rule), listOf(1L to show("cafe show", 200), 1L to show("Cafe Show", 50), 2L to show("Cafe Show", 300), 1L to show("Cafe Show Extra", 400)),
            taken = emptySet(), held = emptyList(), now = 100)
        assertEquals(listOf(200L), plan.map { it.second.start })
    }

    @Test fun a_keyword_rule_reads_the_description_and_records_a_showing_once() {
        val plan = planNew(listOf(RecordingRule(true, "arsenal")), listOf(1L to show("Match", 200, "Arsenal at home"), 2L to show("Match", 200, "Arsenal at home")),
            taken = emptySet(), held = emptyList(), now = 100)
        assertEquals(listOf(1L), plan.map { it.first })
    }

    @Test fun cancelled_and_already_held_showings_are_left_alone() {
        val rule = RecordingRule(true, "news")
        val list = listOf(1L to show("News", 200), 1L to show("News", 300))
        assertEquals(emptyList<Long>(), planNew(listOf(rule), list, setOf(programmeKey(1, 200)), listOf("NEWS" to 300L), 100).map { it.second.start })
    }

    @Test fun rules_survive_saving() {
        for (rule in listOf(RecordingRule(false, "A\tshow", 7), RecordingRule(true, "news"))) assertEquals(rule, RecordingRule.decode(rule.encode()))
        assertNull(RecordingRule.decode("nonsense"))
    }
}
