# Quét và chấm bài viết tay

Luồng dành cho tài khoản `Learner`:

1. Gửi ảnh `multipart/form-data` (`Image`) đến `POST /api/learner-essays/scan`. API trả `result.text` để hiển thị trong ô có thể sửa. OCR cố bỏ chữ in, chữ bị gạch/xóa và chỉ giữ bản viết cuối cùng. Nếu có đoạn khó đọc, `result.needsReview` là `true` và `result.text` chứa `[không rõ]`; người học cần sửa đoạn đó.
2. Người học kiểm tra bản chép và sửa sai lệch trước khi lưu. Gửi `Image`, `ContentText` đã sửa và `OriginalOcrText` từ bước quét đến `POST /api/learner-essays` (hoặc `PUT /api/learner-essays/{id}/draft`). Dùng `result.id` cho bước tiếp theo. Khi sửa bản đã lưu, dùng `PUT /api/learner-essays/{id}`.
3. Sau khi người học bấm xác nhận/chấm bài, gửi `POST /api/learner-essays/{id}/grade` với JSON:

   ```json
   {
     "confirmedText": "Bản chép đã được kiểm tra và lưu",
     "certificateLevelId": 1,
     "topic": "Chủ đề bài viết (tùy chọn)"
   }
   ```

   `confirmedText` phải khớp chính xác với `ContentText` đã lưu (sau khi bỏ khoảng trắng ở hai đầu). Nếu không khớp hoặc còn dấu `[không rõ]`, API từ chối để người học sửa bản chép. `certificateLevelId` phải là cấp độ JLPT hợp lệ. API dùng luồng chấm bài viết và quota hiện có, trả `result.grading` gồm điểm, tiêu chí, `corrections` (`original`, `suggestion`, `reason`), hoặc `gradingNote` nếu AI chưa chấm được. `result.submissionId` dùng để xem lại qua `GET /api/PracticeSubmission/{submissionId}`.

Ảnh/OCR chỉ tạo bản xem trước; backend không tự chấm ngay sau khi quét. Nhận diện chữ bị xóa dựa vào AI thị giác nên người học vẫn phải xác nhận bản chép. Giao diện nên cho sửa toàn bộ văn bản và chỉ bật nút chấm sau thao tác xác nhận rõ ràng.
