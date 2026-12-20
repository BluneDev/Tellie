package dev.blune.tellie.recording

import org.junit.Assert.assertEquals
import org.junit.Test

class GuideRecordingsTest {
    private val min = 60_000L
    private val start = 1_000_000L * min
    private val stop = start + 60 * min

    private fun span(status: RecStatus, from: Long = start, to: Long = stop, ch: Long? = 1, prog: Long? = start, title: String = "News", bytes: Long = 10, provider: Long = 1) =
        RecordedSpan(provider, ch, title, prog, from, to, status, bytes)

    private fun mark(vararg spans: RecordedSpan, ch: Long = 1, title: String = "News", provider: Long = 1) =
        GuideRecordings.mark(spans.toList(), provider, ch, title, start, stop)

    @Test fun nothingRecordedIsNone() = assertEquals(GuideMark.NONE, mark())

    @Test fun scheduledAndRunning() {
        assertEquals(GuideMark.SCHEDULED, mark(span(RecStatus.SCHEDULED)))
        assertEquals(GuideMark.RECORDING, mark(span(RecStatus.RECORDING)))
    }

    @Test fun wholeProgrammeRecordedWithinTwoMinutesSlack() {
        assertEquals(GuideMark.RECORDED, mark(span(RecStatus.DONE)))
        assertEquals(GuideMark.RECORDED, mark(span(RecStatus.DONE, from = start + 2 * min, to = stop - 2 * min)))
    }

    @Test fun partRecordedWhenItStartedLateOrEndedEarly() {
        assertEquals(GuideMark.PART, mark(span(RecStatus.STOPPED, from = start + 10 * min)))
        assertEquals(GuideMark.PART, mark(span(RecStatus.DONE, to = stop - 5 * min)))
    }

    @Test fun anEmptyOrFailedFileIsNothing() {
        assertEquals(GuideMark.NONE, mark(span(RecStatus.DONE, bytes = 0)))
        assertEquals(GuideMark.NONE, mark(span(RecStatus.SKIPPED)))
    }

    @Test fun theSameChannelListedTwiceCountsByTitleAndTime() {
        val other = span(RecStatus.RECORDING, ch = 2, prog = null)
        assertEquals(GuideMark.RECORDING, mark(other, ch = 1))
        assertEquals(GuideMark.NONE, mark(other, ch = 1, title = "Weather"))
        assertEquals(GuideMark.NONE, mark(other, ch = 1, provider = 9))
    }

    @Test fun anotherShowAtAnotherTimeDoesNotMatch() {
        assertEquals(GuideMark.NONE, mark(span(RecStatus.SCHEDULED, from = stop + min, to = stop + 60 * min, ch = 2, prog = null)))
    }

    @Test fun aRecordingPaddedIntoTheProgrammeBeforeItDoesNotMarkThatOne() {
        // two programmes with one title in a row; the second is scheduled 5 minutes early, so it overlaps the first
        val second = span(RecStatus.SCHEDULED, from = stop - 5 * min, to = stop + 65 * min, prog = stop)
        assertEquals(GuideMark.NONE, GuideRecordings.mark(listOf(second), 1, 1, "News", start, stop))
        assertEquals(GuideMark.NONE, GuideRecordings.mark(listOf(second), 1, 2, "News", start, stop)) // the channel's other entry
        assertEquals(GuideMark.SCHEDULED, GuideRecordings.mark(listOf(second), 1, 1, "News", stop, stop + 60 * min))
    }

    @Test fun recordNowCountsWhereItOverlapsByMoreThanTheSlack() {
        val now = span(RecStatus.RECORDING, from = start + 20 * min, to = stop + 5 * min, prog = null)
        assertEquals(GuideMark.RECORDING, mark(now, ch = 2))
        assertEquals(GuideMark.NONE, GuideRecordings.mark(listOf(now), 1, 2, "News", start - 60 * min, start + 21 * min)) // 1 minute of overlap
    }

    @Test fun theStrongestMarkWins() {
        assertEquals(GuideMark.RECORDING, mark(span(RecStatus.DONE, to = stop - 20 * min), span(RecStatus.RECORDING)))
    }

    @Test fun aRunningRecordingEndsAtNow() {
        val e = RecordingEntity(providerId = 1, channelId = 1, channelName = "x", channelLogo = null, title = "News", description = null,
            scheduledStart = start, scheduledEnd = stop, programmeStart = start, actualStart = start + 5 * min, status = RecStatus.RECORDING)
        val s = GuideRecordings.span(e, start + 30 * min)
        assertEquals(start + 5 * min, s.start); assertEquals(start + 30 * min, s.end)
    }
}
