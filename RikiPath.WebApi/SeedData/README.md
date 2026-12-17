# Content Seed Snapshot (`SeedData/`)

Đặt file `content-seed-snapshot.zip` (tải từ nút **Tải gói Seed Data (.zip)** trên trang Admin › **Duyệt nội dung**, hoặc gọi `GET /api/admin/content-snapshot/export`) vào thư mục này:

```
RikiPath.WebApi/SeedData/content-seed-snapshot.zip
```

## Cách hoạt động khi chạy lại DB mới
1. Xóa bảng / tạo DB sạch rồi chạy `dotnet ef database update`.
2. Khởi động `RikiPath.WebApi` ở máy (khi `ContentSeedSnapshot:Enabled = true` và `RunOnStartup = true` trong `appsettings.json`).
3. Server tự động đọc `SeedData/content-seed-snapshot.zip`, nạp toàn bộ 27 bảng danh mục & học liệu (Bài học, Từ vựng, Kanji, Ngữ pháp, Đoạn đọc/nghe, Bài luyện tập, Đề thi thử, Câu hỏi, Đáp án, Cấu hình Placement, SRS Template...) **giữ nguyên 100% `Id` và các `AudioUrl`/`ImageUrl` từ AWS S3 & Supabase**, khôi phục khóa ngoại tự tham chiếu và tự đồng bộ lại PostgreSQL Sequence (`setval`).
4. **Chỉ chạy đúng 1 lần duy nhất (`OnlyWhenEmpty = true`):** Từ lần khởi động thứ 2 trở đi (hoặc trên VPS đã có dữ liệu học liệu), server chỉ kiểm tra `EXISTS(...)` trong `< 1 ms` rồi bỏ qua hoàn toàn, không đọc lại file `.zip` và không nạp lại nội dung đã chỉnh sửa/xóa. Chỉ khi bạn xóa sạch bảng DB và migrate lại thì nó mới tự seed lại đúng 1 lần nữa.
