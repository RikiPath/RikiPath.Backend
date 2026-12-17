namespace RikiPath.Infrastructure.Options;

public sealed class ContentSeedSnapshotOptions
{
    public const string SectionName = "ContentSeedSnapshot";

    /// <summary>Bật/tắt cơ chế đọc file snapshot học liệu.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tự động kiểm tra và seed học liệu từ file snapshot khi khởi động server.</summary>
    public bool RunOnStartup { get; set; } = true;

    /// <summary>Chỉ tự động nạp đúng 1 lần khi DB học liệu đang trống (chưa có Lesson/Vocabulary/Kanji/Grammar/MockTest/Practice/Passage).</summary>
    public bool OnlyWhenEmpty { get; set; } = true;

    /// <summary>Đường dẫn file snapshot (.zip) tương đối theo thư mục WebApi hoặc đường dẫn tuyệt đối.</summary>
    public string FilePath { get; set; } = "SeedData/content-seed-snapshot.zip";
}
