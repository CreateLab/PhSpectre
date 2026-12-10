using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PhSpectre.ColorGrading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhSpectre.Avalonia.Services;

public sealed record AutomationLookPreview(string Label, byte[]? Jpeg);

public sealed partial class AppAutomation
{
    private const int LookPreviewSide = 384, MaxLookPreviews = 9, CompareGap = 12;

    public async Task<(byte[] Bytes, string MimeType)> Preview(int maxSide, bool jpeg, string? mask, bool compare = false, bool grid = false)
    {
        if (compare && mask != null) throw new InvalidOperationException("Pass either compare or a mask, not both.");
        var (image, alpha) = await Shown(false, mask);
        using (image)
        {
            var before = compare ? await OnUi(() => { RequirePhoto(); return Process.PrepareBefore(); }) : null;
            return await Task.Run(() =>
            {
                if (alpha != null) AutomationImages.TintMask(image, alpha);
                if (grid) AutomationImages.DrawThirds(image);
                if (before == null) return AutomationImages.Encode(image, maxSide, jpeg);
                using var original = before();
                if (grid) AutomationImages.DrawThirds(original);
                original.Mutate(c => c.Resize(0, image.Height));
                using var pair = new Image<Rgb24>(original.Width + CompareGap + image.Width, image.Height, Color.White.ToPixel<Rgb24>());
                pair.Mutate(c => c.DrawImage(original, new Point(0, 0), 1f).DrawImage(image, new Point(original.Width + CompareGap, 0), 1f));
                return AutomationImages.Encode(pair, maxSide, jpeg);
            });
        }
    }

    public async Task<IReadOnlyList<AutomationLookPreview>> PreviewLooks(IReadOnlyList<string>? looks, string? category)
    {
        if (looks is not { Count: > 0 } && string.IsNullOrWhiteSpace(category))
            throw new InvalidOperationException("Pass looks (ids or names from list_looks) or a category.");
        await Settle();
        var (basis, picked, skipped) = await OnUi(() =>
        {
            RequirePhoto();
            var items = looks is { Count: > 0 }
                ? looks.Select(look => Process.Items.FirstOrDefault(i => i.Entry.Id == look)
                    ?? Process.Items.FirstOrDefault(i => string.Equals(i.Name, look, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Look '{look}' not found. Use list_looks.")).ToList()
                : Process.Items.Where(i => string.Equals(i.Entry.Category, category!.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0)
                throw new InvalidOperationException($"No looks in '{category}'. Categories: {string.Join(", ", Process.Items.Select(i => i.Entry.Category).Where(c => c.Length > 0).Distinct().Order())}.");
            return (Process.LookBasis(LookPreviewSide),
                items.Take(MaxLookPreviews).Select(i => i.Entry).ToList(),
                items.Skip(MaxLookPreviews).Select(i => i.Name).ToList());
        });
        using (basis)
        {
            var library = Process.Grades;
            return await Task.Run(() =>
            {
                var previews = new List<AutomationLookPreview> { new("Without a look", AutomationImages.Encode(basis.Clone(), LookPreviewSide, true).Bytes) };
                foreach (var entry in picked)
                {
                    try
                    {
                        using var graded = Image.Load<Rgb24>(ThumbnailRenderer.Render(basis, library.Load(entry)));
                        previews.Add(new($"{entry.Name} (id {entry.Id})", AutomationImages.Encode(graded, LookPreviewSide, true).Bytes));
                    }
                    catch (Exception ex) when (ex is FormatException or System.IO.IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
                    {
                        previews.Add(new($"{entry.Name}: could not be loaded", null));
                    }
                }
                if (skipped.Count > 0) previews.Add(new($"Not shown, ask for them by name: {string.Join(", ", skipped)}", null));
                return (IReadOnlyList<AutomationLookPreview>)previews;
            });
        }
    }
}
