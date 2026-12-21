using Tellie.Playback;

namespace Tellie.Tests;

public sealed class VlcLibrariesTests
{
    [Fact] public void Libvlc_on_linux_prefers_the_versioned_name() => Assert.Equal(new[] { "libvlc.so.5", "libvlc.so" }, VlcLibraries.Candidates("libvlc", linux: true));
    [Fact] public void Libvlccore_on_linux_prefers_the_versioned_name() => Assert.Equal(new[] { "libvlccore.so.9", "libvlccore.so" }, VlcLibraries.Candidates("libvlccore", linux: true));
    [Fact] public void Other_libraries_are_left_alone() => Assert.Empty(VlcLibraries.Candidates("libc", linux: true));
    [Fact] public void Nothing_is_mapped_off_linux() => Assert.Empty(VlcLibraries.Candidates("libvlc", linux: false));
    [Fact] public void Install_twice_does_not_throw() { VlcLibraries.Install(); VlcLibraries.Install(); }
}
