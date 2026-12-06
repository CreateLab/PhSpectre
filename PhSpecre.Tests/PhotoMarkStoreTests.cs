using PhSpectre.Services;
using Xunit;

namespace PhSpecre.Tests;

public class PhotoMarkStoreTests
{
    [Fact]
    public void Marks_persist_and_an_empty_mark_forgets_the_photo()
    {
        var file = Path.Combine(Path.GetTempPath(), $"marks_{Guid.NewGuid():N}.json");
        try
        {
            var store = new PhotoMarkStore(file);
            store.Set(@"C:\shots\a.jpg", new PhotoMark(4, 1));
            store.Set(@"C:\shots\b.jpg", new PhotoMark(9, 7));

            var again = new PhotoMarkStore(file);
            Assert.Equal(new PhotoMark(4, 1), again.Get(@"C:\shots\a.jpg"));
            Assert.Equal(new PhotoMark(5, 2), again.Get(@"C:\shots\b.jpg"));
            Assert.True(again.Get(@"C:\shots\none.jpg").IsEmpty);

            again.Set(@"C:\shots\a.jpg", default);
            Assert.True(new PhotoMarkStore(file).Get(@"C:\shots\a.jpg").IsEmpty);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void A_broken_file_is_set_aside_and_the_store_starts_empty()
    {
        var file = Path.Combine(Path.GetTempPath(), $"marks_{Guid.NewGuid():N}.json");
        File.WriteAllText(file, "{ not json");
        try
        {
            var store = new PhotoMarkStore(file);
            Assert.True(store.Get("x").IsEmpty);
            store.Set("x", new PhotoMark(2, 0));
            Assert.Equal(2, new PhotoMarkStore(file).Get("x").Rating);
        }
        finally
        {
            File.Delete(file);
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(file) + "*")) File.Delete(f);
        }
    }
}
