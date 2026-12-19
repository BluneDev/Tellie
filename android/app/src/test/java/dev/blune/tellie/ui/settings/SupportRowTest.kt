package dev.blune.tellie.ui.settings

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SupportRowTest {
    @Test fun supportLabelIsTheUrlWithoutScheme() {
        assertEquals(SUPPORT_URL.removePrefix("https://"), SUPPORT_LABEL)
        assertTrue(SUPPORT_URL.startsWith("https://ko-fi.com/"))
    }

    @Test fun siteLabelIsTheSiteUrlWithoutSchemeOrSlash() {
        assertEquals("github.com/BluneDev/Tellie", SITE_LABEL)
        assertEquals("https://$SITE_LABEL/", SITE_URL)
    }

    @Test fun contactIsTheIssuesPage() {
        assertEquals("https://$CONTACT_LABEL", CONTACT_URL)
    }
}
