namespace SMonitor.Core.Clipboard;

public enum ClipKind { Text = 0, Image = 1, Screenshot = 2, Files = 3 }

public sealed class ClipItem
{
    public long Id { get; set; }
    public ClipKind Kind { get; set; }
    public string? Text { get; set; }
    public string? Ocr { get; set; }
    public string? ImagePath { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string Source { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public bool Pinned { get; set; }
    public int UseCount { get; set; }
    public string Hash { get; set; } = "";

    public bool IsImage => Kind is ClipKind.Image or ClipKind.Screenshot;

    /// <summary>Single-line preview for lists.</summary>
    public string Preview
    {
        get
        {
            switch (Kind)
            {
                case ClipKind.Image: return $"Изображение {Width}×{Height}";
                case ClipKind.Screenshot: return $"Скриншот {Width}×{Height}";
                default:
                    var t = (Text ?? "").Trim();
                    var nl = t.IndexOfAny(new[] { '\r', '\n' });
                    var line = nl >= 0 ? t[..nl] + " …" : t;
                    return line.Length > 160 ? line[..160] + "…" : line;
            }
        }
    }

    public string KindLabel => Kind switch
    {
        ClipKind.Text => "Текст",
        ClipKind.Image => "Картинка",
        ClipKind.Screenshot => "Скриншот",
        _ => "Файлы",
    };
}
