package dev.blune.tellie.data.catalogue

import org.junit.Assert.assertEquals
import org.junit.Test

class NameCaseTest {
    @Test fun capitalises_only_names_written_all_in_capitals() {
        listOf(
            "BBC ONE HD" to "BBC One HD",
            "SKY NEWS (720p)" to "Sky News (720p)",
            "UK: SKY SPORTS F1" to "UK: Sky Sports F1",
            "FR | CANAL+ SPORT" to "FR | Canal+ Sport",
            "ITV4 +1" to "ITV4 +1",
            "MEN'S HEALTH TV" to "Men's Health TV",
            "A&E" to "A&E",
            "TNT SPORTS 2 UHD" to "TNT Sports 2 UHD",
            "THE HISTORY CHANNEL" to "The History Channel",
            "Sky Sports MAIN EVENT" to "Sky Sports MAIN EVENT",
            "" to "",
        ).forEach { (name, expected) -> assertEquals(expected, NameCase.capitalise(name)) }
    }
}
