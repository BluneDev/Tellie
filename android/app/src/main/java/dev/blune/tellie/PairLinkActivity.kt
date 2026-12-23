package dev.blune.tellie

import android.app.Activity
import android.os.Bundle
import dev.blune.tellie.data.sync.linkedMaster

/** A tellie://pair link (a main box's QR code): hands the address to the app, which asks before doing anything with it. */
class PairLinkActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        intent?.dataString?.let(::linkedMaster)?.let { box ->
            (application as IptvApp).container.sync.linked.value = box
            (packageManager.getLaunchIntentForPackage(packageName) ?: packageManager.getLeanbackLaunchIntentForPackage(packageName))?.let(::startActivity)
        }
        finish()
    }
}
