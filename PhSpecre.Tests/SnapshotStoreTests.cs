using PhSpectre.Rendering;
using PhSpectre.Services;
using Xunit;

namespace PhSpecre.Tests;

public class SnapshotStoreTests
{
    private static PhotoEdit Edit(float exposure) =>
        new(null, 100, true, null, 100, true, null, false, new PhotoAdjust { Exposure = exposure });

    [Fact]
    public void Snapshots_survive_a_restart_and_can_be_removed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"snap_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SnapshotStore(path);
            store.Add("a|1|x", "Warm", Edit(1));
            store.Add("a|1|x", "Cool", Edit(-1));
            Assert.Empty(store.Get("other"));

            var again = new SnapshotStore(path);
            var list = again.Get("a|1|x");
            Assert.Equal(["Warm", "Cool"], list.Select(s => s.Name));
            Assert.Equal(1f, list[0].Edit.Adjust.Exposure);

            again.Remove("a|1|x", list[0]);
            Assert.Equal(["Cool"], new SnapshotStore(path).Get("a|1|x").Select(s => s.Name));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Only_the_newest_snapshots_of_a_photo_are_kept()
    {
        var path = Path.Combine(Path.GetTempPath(), $"snap_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SnapshotStore(path);
            for (int i = 0; i < SnapshotStore.MaxPerPhoto + 5; i++) store.Add("k", $"s{i}", Edit(i));
            var list = store.Get("k");
            Assert.Equal(SnapshotStore.MaxPerPhoto, list.Count);
            Assert.Equal("s5", list[0].Name);
        }
        finally { File.Delete(path); }
    }
}
