namespace RikiPath.Domain;

/// <summary>
/// Built-in default JLPT learning-path recommendation criteria (PRE_N5 → N5 through N2 → N2)
/// seeded automatically when Admin has not configured any LearningPathCriteria yet.
/// Admin can edit, add, or remove any pair afterwards in /admin/ai-config.
/// </summary>
public static class DefaultLearningPathCriteriaSeed
{
    public static List<LearningPathCriteriaSet> CreateAll() =>
    [
        CreateSet(
            starting: "PRE_N5",
            goal: "N5",
            description: "Xây dựng nền tảng từ con số 0 (Hiragana, Katakana, từ vựng & ngữ pháp sơ cấp) để đạt chuẩn đầu ra JLPT N5.",
            vocabWeight: 25, kanjiWeight: 20, grammarWeight: 25, readingWeight: 15, listeningWeight: 15,
            goalCriteria:
            [
                "Đọc viết thành thạo bảng chữ Hiragana, Katakana và nắm khoảng 100 chữ Kanji nền tảng N5.",
                "Ghi nhớ và vận dụng được khoảng 800 từ vựng giao tiếp đời sống hằng ngày ở mức N5.",
                "Sử dụng chính xác trợ từ cơ bản, thể lịch sự です/ます và các mẫu câu sơ cấp N5.",
                "Đọc hiểu thông báo, đoạn văn ngắn và nghe hiểu hội thoại chậm, rõ ràng về chủ đề quen thuộc.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N5",
                vocabTarget: 65, kanjiTarget: 65, grammarTarget: 65, readingTarget: 60, listeningTarget: 60,
                vocabNote: "Nắm chắc từ vựng sinh hoạt hằng ngày, số đếm, thời gian và cách đọc cơ bản N5.",
                kanjiNote: "Nhận diện mặt chữ, nghĩa và cách đọc thông dụng của nhóm 100 Kanji nền tảng N5.",
                grammarNote: "Phân biệt đúng trợ từ は/が/を/に/で/へ và chia động từ thể ます, て, ない.",
                readingNote: "Tìm nhanh thông tin chính (thời gian, địa điểm, hành động) trong đoạn văn ngắn N5.",
                listeningNote: "Nghe bắt từ khóa trong hội thoại chậm về mua sắm, đi lại và sinh hoạt hằng ngày."),
            focusTopics:
            [
                "Bảng chữ cái & phát âm chuẩn",
                "Trợ từ cơ bản và chia động từ N5",
                "100 Kanji nền tảng N5",
                "Giao tiếp đời sống hằng ngày",
            ],
            avoidTopics:
            [
                "Kính ngữ phức tạp cấp N3–N2",
                "Đoạn đọc dài nhiều mệnh đề phụ",
            ],
            additionalInstructions: "Ưu tiên củng cố từ vựng, Kanji và ngữ pháp nền tảng trong các ngày đầu trước khi tăng dần bài đọc hiểu và nghe hiểu."),

        CreateSet(
            starting: "N5",
            goal: "N5",
            description: "Củng cố lỗ hổng kiến thức sơ cấp, chuẩn hóa kỹ năng làm bài và nâng độ chắc chắn cho kỳ thi JLPT N5.",
            vocabWeight: 20, kanjiWeight: 20, grammarWeight: 25, readingWeight: 15, listeningWeight: 20,
            goalCriteria:
            [
                "Củng cố toàn bộ từ vựng, Kanji N5 và giảm tối đa lỗi nhầm lẫn cách đọc gần giống nhau.",
                "Nắm vững biến đổi thể động từ, tính từ và các cấu trúc ghép câu trọng tâm của N5.",
                "Đọc hiểu chính xác thông báo, lịch trình và đoạn văn ngắn trong giới hạn thời gian thi.",
                "Nghe hiểu ổn định các dạng hỏi đáp ngắn và tình huống giao tiếp chuẩn JLPT N5.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N5",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 65, listeningTarget: 65,
                vocabNote: "Ôn chắc từ vựng dễ nhầm, phó từ tần suất và cụm từ cố định hay gặp trong đề N5.",
                kanjiNote: "Luyện nhận diện nhanh 100 Kanji N5 theo ngữ cảnh câu thay vì học rời rạc.",
                grammarNote: "Luyện sắp xếp câu và phân biệt mẫu câu chỉ mục đích, nguyên nhân, yêu cầu N5.",
                readingNote: "Đọc tìm ý chính và đối chiếu điều kiện trong thông báo, thư ngắn N5.",
                listeningNote: "Bắt nhanh câu hỏi trọng tâm và từ phủ định/đổi ý trong hội thoại N5."),
            focusTopics:
            [
                "Ôn tổng hợp ngữ pháp N5 dễ nhầm",
                "Kanji & từ vựng xuất hiện nhiều trong đề N5",
                "Đọc hiểu thông báo và đoạn ngắn",
                "Nghe hiểu phản xạ tình huống N5",
            ],
            avoidTopics:
            [
                "Kiến thức vượt cấp N4–N3 khi N5 chưa vững",
            ],
            additionalInstructions: "Phân bổ nhiều hơn cho các kỹ năng có điểm Placement dưới 65%, kết hợp luyện nghe đều đặn mỗi chặng."),

        CreateSet(
            starting: "N5",
            goal: "N4",
            description: "Nâng cấp từ nền tảng N5 lên trình độ sơ trung cấp JLPT N4 với khả năng đọc đoạn vừa và nghe hội thoại tự nhiên.",
            vocabWeight: 20, kanjiWeight: 20, grammarWeight: 25, readingWeight: 15, listeningWeight: 20,
            goalCriteria:
            [
                "Mở rộng vốn từ lên khoảng 1.500 từ và khoảng 300 chữ Kanji thông dụng cấp độ N4.",
                "Sử dụng thành thạo thể khả năng, bị động, sai khiến, câu điều kiện và kính ngữ cơ bản N4.",
                "Đọc hiểu thư từ, thông báo và bài đọc ngắn – trung bình về chủ đề học tập, công việc.",
                "Nghe hiểu nội dung chính và ý định người nói trong hội thoại tốc độ tự nhiên mức N4.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N4",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 65, listeningTarget: 65,
                vocabNote: "Phân biệt tự động từ – tha động từ, từ đồng nghĩa và từ vựng đời sống cấp N4.",
                kanjiNote: "Ghi nhớ 300 Kanji N4 kèm từ ghép phổ biến để đọc trôi chảy hơn.",
                grammarNote: "Làm chủ các thể động từ (khả năng, bị động, sai khiến), câu điều kiện và cho–nhận.",
                readingNote: "Xác định chủ ngữ ẩn, từ nối chỉ quan hệ nguyên nhân – kết quả trong bài đọc N4.",
                listeningNote: "Nghe hiểu chuỗi hành động tiếp theo và lý do lựa chọn trong hội thoại N4."),
            focusTopics:
            [
                "Tự động từ & tha động từ N4",
                "Thể bị động, sai khiến và điều kiện",
                "Kính ngữ cơ bản và cách cho–nhận",
                "300 Kanji thông dụng N4",
                "Nghe hiểu hội thoại đời sống N4",
            ],
            avoidTopics:
            [
                "Ngữ pháp văn viết học thuật cấp N2–N1",
            ],
            additionalInstructions: "Đi tuần tự từ củng cố điểm hổng N5 sang kiến thức cốt lõi N4, tăng dần tỷ trọng đọc và nghe."),

        CreateSet(
            starting: "N5",
            goal: "N3",
            description: "Lộ trình dài hạn nâng từ nền tảng N5 qua chặng đệm N4 lên trình độ trung cấp JLPT N3.",
            vocabWeight: 20, kanjiWeight: 20, grammarWeight: 20, readingWeight: 20, listeningWeight: 20,
            goalCriteria:
            [
                "Hoàn thiện vững nền tảng N4 trước khi chuyển sâu sang từ vựng và ngữ pháp trung cấp N3.",
                "Tích lũy khoảng 3.700 từ vựng và 650 chữ Kanji trung cấp phục vụ đọc báo, thông báo.",
                "Đọc hiểu mạch lạc văn bản trung bình, nắm bắt quan điểm tác giả và cấu trúc câu phức N3.",
                "Nghe hiểu hội thoại tốc độ gần tự nhiên, nắm được mục đích và thái độ của người nói.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N3",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 65, listeningTarget: 65,
                vocabNote: "Xây hệ thống từ ghép Hán tự, từ láy và cụm động từ thiết yếu từ N4 lên N3.",
                kanjiNote: "Học Kanji theo bộ thủ và từ ghép từ 300 chữ N4 tiến lên 650 chữ N3.",
                grammarNote: "Nắm chắc các mẫu câu diễn đạt giả định, nhượng bộ, truyền đạt và quan điểm N3.",
                readingNote: "Rèn đọc bài ngắn và trung bình, nhận diện từ nối chuyển ý và câu chủ đề.",
                listeningNote: "Luyện nghe nắm ý chính, phản xạ nhanh và hiểu ngụ ý trong hội thoại N3."),
            focusTopics:
            [
                "Chặng đệm ngữ pháp & Kanji N4 vững chắc",
                "650 Kanji trung cấp theo nhóm nghĩa",
                "Ngữ pháp diễn đạt quan điểm & nguyên nhân N3",
                "Đọc hiểu bài trung bình và tìm thông tin",
                "Nghe hiểu tốc độ tự nhiên N3",
            ],
            avoidTopics:
            [
                "Nhảy thẳng vào bài đọc dài N3 khi nền tảng N4 chưa đạt",
            ],
            additionalInstructions: "Xây theo bậc thang N4 → N3, ưu tiên bù kỹ năng yếu trước khi tăng độ dài bài đọc và tốc độ bài nghe."),

        CreateSet(
            starting: "N5",
            goal: "N2",
            description: "Lộ trình nhiều chặng từ sơ cấp N5 qua N4, N3 tiến tới trình độ trung cao cấp JLPT N2.",
            vocabWeight: 18, kanjiWeight: 17, grammarWeight: 20, readingWeight: 25, listeningWeight: 20,
            goalCriteria:
            [
                "Hoàn thiện từng chặng nền tảng N4 và trung cấp N3 liên tục, không bỏ sót kỹ năng yếu.",
                "Mở rộng vốn từ lên khoảng 6.000 từ và 1.000 chữ Kanji cho văn bản đời sống – công sở N2.",
                "Đọc hiểu được bài bình luận, hướng dẫn, đối chiếu hai văn bản và tìm thông tin nhanh N2.",
                "Nghe hiểu tốt hội thoại công việc, tin tức ngắn và câu hỏi tổng hợp nhiều thông tin N2.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N2",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 70, listeningTarget: 65,
                vocabNote: "Phát triển vốn từ Hán–Nhật, phó từ và cụm từ cố định theo từng chặng N4 → N3 → N2.",
                kanjiNote: "Tích lũy bền vững lên mốc 1.000 chữ Kanji gắn liền với từ ghép thực tế.",
                grammarNote: "Phân biệt sắc thái ngữ pháp tương đương trong văn nói và văn viết N3–N2.",
                readingNote: "Rèn kỹ năng đọc hiểu lập luận, so sánh quan điểm và quản lý thời gian đọc N2.",
                listeningNote: "Luyện nghe ghi chú ý chính, điều kiện ràng buộc và suy luận ý định người nói."),
            focusTopics:
            [
                "Xây chắc bậc thang N4 → N3 → N2",
                "Hệ thống từ ghép Hán–Nhật & 1.000 Kanji",
                "Ngữ pháp văn viết và sắc thái diễn đạt",
                "Đọc hiểu lập luận và đối chiếu thông tin",
                "Nghe hiểu tình huống công sở & tổng hợp",
            ],
            avoidTopics:
            [
                "Ôn dàn trải N2 khi chưa lấp lỗ hổng N4–N3",
            ],
            additionalInstructions: "Giữ nhịp học bền vững theo từng chặng nhỏ, ưu tiên kỹ năng có khoảng cách cấp độ lớn nhất."),

        CreateSet(
            starting: "N4",
            goal: "N4",
            description: "Củng cố toàn diện kiến thức N4, xử lý điểm yếu từng kỹ năng và chuẩn bị sẵn sàng cho kỳ thi JLPT N4.",
            vocabWeight: 20, kanjiWeight: 20, grammarWeight: 25, readingWeight: 15, listeningWeight: 20,
            goalCriteria:
            [
                "Thành thạo vốn từ vựng, tự động từ – tha động từ và 300 chữ Kanji trọng tâm N4.",
                "Vận dụng chính xác thể khả năng, bị động, sai khiến, điều kiện và kính ngữ sơ cấp N4.",
                "Đọc hiểu mạch lạc đoạn văn trung bình và thông báo thực tế trong đề thi N4.",
                "Nghe hiểu chắc các dạng câu hỏi nhiệm vụ, điểm chính và phản xạ nhanh N4.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N4",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 65, listeningTarget: 65,
                vocabNote: "Ôn kỹ từ dễ nhầm, phó từ và cặp tự động từ – tha động từ N4.",
                kanjiNote: "Luyện đọc nhanh Kanji N4 trong câu hoàn chỉnh và bài đọc ngắn.",
                grammarNote: "Củng cố mẫu câu ghép, điều kiện (と/ば/たら/なら) và kính ngữ cơ bản.",
                readingNote: "Luyện tìm dẫn chứng trực tiếp trong văn bản N4 để tránh chọn theo cảm tính.",
                listeningNote: "Tập trung nghe từ chuyển ý và điều kiện loại trừ trong hội thoại N4."),
            focusTopics:
            [
                "Tổng ôn thể động từ và câu điều kiện N4",
                "Tự động từ – tha động từ và kính ngữ cơ bản",
                "300 Kanji & từ vựng trọng tâm N4",
                "Đọc hiểu đoạn vừa & thông báo N4",
                "Nghe hiểu tình huống giao tiếp N4",
            ],
            avoidTopics:
            [
                "Nhồi nhét ngữ pháp N3 khi các mảng N4 chưa ổn định",
            ],
            additionalInstructions: "Tập trung bù kỹ năng yếu từ bài Placement và giữ cân bằng giữa ngữ pháp, đọc hiểu và nghe hiểu."),

        CreateSet(
            starting: "N4",
            goal: "N3",
            description: "Chuyển tiếp từ sơ trung cấp N4 lên trung cấp JLPT N3, nâng cao năng lực đọc hiểu và nghe hiểu tự nhiên.",
            vocabWeight: 20, kanjiWeight: 20, grammarWeight: 20, readingWeight: 20, listeningWeight: 20,
            goalCriteria:
            [
                "Mở rộng vốn từ lên khoảng 3.700 từ và 650 chữ Kanji trung cấp N3.",
                "Nắm vững hệ thống ngữ pháp trung cấp diễn đạt nguyên nhân, nhượng bộ, đánh giá và truyền đạt.",
                "Đọc hiểu tốt bài văn ngắn, trung bình, bài dài và tra cứu thông tin trong đề N3.",
                "Nghe hiểu chính xác hội thoại tốc độ tự nhiên, nắm được mục đích và thái độ người nói.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N3",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 68, listeningTarget: 68,
                vocabNote: "Mở rộng từ ghép Hán–Nhật, từ đồng nghĩa gần nghĩa và cách kết hợp từ tự nhiên N3.",
                kanjiNote: "Học nhóm Kanji N3 có âm On giống nhau và luyện nhận diện nhanh trong ngữ cảnh.",
                grammarNote: "Phân biệt các nhóm ngữ pháp gần nghĩa và cấu trúc văn viết – văn nói N3.",
                readingNote: "Rèn phân tích cấu trúc đoạn văn, từ chỉ thị và quan điểm chính của tác giả.",
                listeningNote: "Luyện nghe dạng hiểu nhiệm vụ, hiểu điểm chính và phản xạ câu ngắn N3."),
            focusTopics:
            [
                "650 Kanji và từ ghép Hán–Nhật N3",
                "Nhóm ngữ pháp đồng nghĩa dễ nhầm N3",
                "Đọc hiểu bài trung bình, dài và tìm thông tin",
                "Nghe hiểu tốc độ tự nhiên và ngữ điệu N3",
            ],
            avoidTopics:
            [
                "Học thuộc máy móc không gắn với ngữ cảnh câu",
            ],
            additionalInstructions: "Giữ cân bằng cả 5 kỹ năng, ưu tiên tăng số bài ở kỹ năng yếu hơn mục tiêu N3."),

        CreateSet(
            starting: "N4",
            goal: "N2",
            description: "Lộ trình nâng cao từ N4 qua chặng trung cấp N3 lên chuẩn trung cao cấp JLPT N2.",
            vocabWeight: 18, kanjiWeight: 17, grammarWeight: 20, readingWeight: 25, listeningWeight: 20,
            goalCriteria:
            [
                "Vượt chắc mốc trung cấp N3 làm nền trước khi luyện sâu cấu trúc và bài đọc N2.",
                "Tích lũy vốn từ 6.000 từ và 1.000 chữ Kanji thường dùng trong tin tức, công việc N2.",
                "Đọc hiểu chính xác bài luận, so sánh hai văn bản và lọc thông tin phức tạp N2.",
                "Nghe hiểu ổn định hội thoại công sở, thảo luận và bài nghe tổng hợp N2.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N2",
                vocabTarget: 70, kanjiTarget: 70, grammarTarget: 70, readingTarget: 70, listeningTarget: 68,
                vocabNote: "Phát triển hệ thống từ vựng học thuật – công sở và collocation chuẩn N3–N2.",
                kanjiNote: "Mở rộng bền vững từ 650 Kanji N3 lên 1.000 Kanji N2 theo cụm từ ghép.",
                grammarNote: "Làm chủ các mẫu câu văn viết, nhượng bộ, giới hạn và nhấn mạnh mức N3–N2.",
                readingNote: "Tăng cường đọc hiểu lập luận, suy luận ý tác giả và đối chiếu hai quan điểm.",
                listeningNote: "Luyện nghe hiểu tổng hợp, nắm điều kiện ưu tiên và phản xạ tự nhiên N2."),
            focusTopics:
            [
                "Hoàn thiện chặng N3 trước khi tăng tốc N2",
                "Từ vựng Hán–Nhật & 1.000 Kanji N2",
                "Ngữ pháp văn viết & phân biệt sắc thái",
                "Đọc hiểu bài luận và so sánh văn bản",
                "Nghe hiểu công sở & tổng hợp thông tin",
            ],
            avoidTopics:
            [
                "Luyện đề N2 quá sớm khi đọc và ngữ pháp N3 chưa đạt",
            ],
            additionalInstructions: "Phân bổ trọng tâm cho Đọc hiểu và Nghe hiểu song song với củng cố Kanji và Ngữ pháp N3→N2."),

        CreateSet(
            starting: "N3",
            goal: "N3",
            description: "Củng cố vững vàng trình độ trung cấp N3, khắc phục kỹ năng yếu và tăng tốc độ làm bài chuẩn JLPT N3.",
            vocabWeight: 18, kanjiWeight: 17, grammarWeight: 20, readingWeight: 25, listeningWeight: 20,
            goalCriteria:
            [
                "Ôn chắc toàn bộ 650 Kanji và nhóm từ vựng dễ nhầm nghĩa, nhầm cách dùng ở mức N3.",
                "Phân biệt chính xác các cụm ngữ pháp tương đương và hoàn thành tốt dạng đục lỗ đoạn văn N3.",
                "Đọc hiểu ổn định các bài đọc trung bình, bài đọc dài và tìm kiếm thông tin trong thời gian chuẩn.",
                "Nghe hiểu chính xác ý chính, mục đích và cách nói gián tiếp trong hội thoại N3.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N3",
                vocabTarget: 72, kanjiTarget: 72, grammarTarget: 72, readingTarget: 70, listeningTarget: 70,
                vocabNote: "Hệ thống hóa từ đồng nghĩa, phó từ và cụm động từ xuất hiện nhiều trong đề N3.",
                kanjiNote: "Ôn nhóm Kanji gần hình dạng và âm đọc dễ nhầm ở cấp N3.",
                grammarNote: "Tăng độ chính xác cho dạng sắp xếp câu và ngữ pháp theo mạch đoạn văn.",
                readingNote: "Luyện đọc nhanh lấy ý chính, xác định từ thay thế và tránh bẫy suy diễn.",
                listeningNote: "Nắm chắc các mẫu nói tắt, kính ngữ cơ bản và biểu đạt ý định trong nghe hiểu N3."),
            focusTopics:
            [
                "Ngữ pháp đồng nghĩa & đục lỗ đoạn văn N3",
                "Kanji dễ nhầm hình – âm N3",
                "Đọc hiểu bài trung bình, dài và tìm thông tin",
                "Nghe hiểu hội thoại tốc độ tự nhiên N3",
            ],
            avoidTopics:
            [
                "Dàn trải sang N2 trước khi đạt điểm ổn định ở N3",
            ],
            additionalInstructions: "Ưu tiên tăng bài Đọc hiểu và Nghe hiểu kết hợp ôn điểm yếu cụ thể từ kết quả Placement."),

        CreateSet(
            starting: "N3",
            goal: "N2",
            description: "Nâng từ trung cấp N3 lên trung cao cấp JLPT N2, tập trung văn bản công sở, báo chí và nghe hiểu tốc độ tự nhiên.",
            vocabWeight: 15, kanjiWeight: 15, grammarWeight: 20, readingWeight: 25, listeningWeight: 25,
            goalCriteria:
            [
                "Mở rộng vốn từ lên khoảng 6.000 từ và 1.000 chữ Kanji phục vụ đọc báo, tài liệu N2.",
                "Vận dụng chính xác các mẫu ngữ pháp văn viết, sắc thái trang trọng và liên kết đoạn N2.",
                "Đọc hiểu thành thạo bài đọc trung bình, dài, tổng hợp hai bài và tìm kiếm thông tin N2.",
                "Nghe hiểu tốt tốc độ tự nhiên, nắm được lập luận, điều kiện và phản xạ hội thoại N2.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N2",
                vocabTarget: 72, kanjiTarget: 72, grammarTarget: 72, readingTarget: 70, listeningTarget: 70,
                vocabNote: "Nắm chắc từ ghép Hán–Nhật, phó từ mức độ và cách dùng từ theo ngữ cảnh trang trọng N2.",
                kanjiNote: "Học sâu 1.000 Kanji N2 theo cụm từ ghép để tăng tốc độ đọc văn bản dài.",
                grammarNote: "Phân biệt sắc thái tinh tế giữa các cấu trúc văn viết, điều kiện và nhượng bộ N2.",
                readingNote: "Rèn đọc hiểu lập luận, so sánh quan điểm hai bài và tìm dẫn chứng nhanh N2.",
                listeningNote: "Luyện nghe hiểu nhiệm vụ phức hợp, hiểu khái quát và tổng hợp nhiều lựa chọn N2."),
            focusTopics:
            [
                "Từ vựng Hán–Nhật & collocation cấp N2",
                "Ngữ pháp văn viết và liên kết lập luận N2",
                "Đọc hiểu bài luận & so sánh hai văn bản",
                "Nghe hiểu tổng hợp & tình huống công sở N2",
            ],
            avoidTopics:
            [
                "Bỏ qua luyện đọc dài và nghe hiểu tổng hợp",
            ],
            additionalInstructions: "Đẩy mạnh tỷ trọng Đọc hiểu và Nghe hiểu (50%), đồng thời củng cố Ngữ pháp và Từ vựng/Kanji N2."),

        CreateSet(
            starting: "N2",
            goal: "N2",
            description: "Tối ưu độ chính xác, tốc độ xử lý đề và khắc phục điểm yếu chuyên sâu để đạt chứng chỉ JLPT N2.",
            vocabWeight: 15, kanjiWeight: 15, grammarWeight: 20, readingWeight: 25, listeningWeight: 25,
            goalCriteria:
            [
                "Củng cố chính xác từ vựng Hán–Nhật, từ đa nghĩa và 1.000 Kanji xuất hiện dày trong đề N2.",
                "Xử lý chắc chắn các mẫu ngữ pháp dễ nhầm và câu hỏi ngữ pháp theo ngữ cảnh đoạn văn N2.",
                "Đạt tốc độ đọc ổn định cho bài đọc dài, so sánh hai văn bản và tìm thông tin N2.",
                "Nghe hiểu vững các dạng hiểu tổng hợp, phản hồi tức thời và hội thoại tốc độ cao N2.",
            ],
            sectionSkillCriteria: BuildStandardSectionCriteria(
                "N2",
                vocabTarget: 75, kanjiTarget: 75, grammarTarget: 75, readingTarget: 72, listeningTarget: 72,
                vocabNote: "Rà soát nhóm từ đồng nghĩa, phó từ và cụm từ cố định hay gây bẫy trong đề N2.",
                kanjiNote: "Luyện phân biệt nhanh Kanji N2 có cách đọc ngoại lệ và bộ thủ gần giống nhau.",
                grammarNote: "Ôn trọng tâm các cấu trúc trang trọng, hạn định và liên kết mạch văn N2.",
                readingNote: "Tối ưu chiến lược đọc câu hỏi trước, nắm luận điểm tác giả và loại trừ phương án nhiễu.",
                listeningNote: "Luyện ghi chú nhanh ý đối lập và quyết định cuối cùng trong bài nghe tổng hợp N2."),
            focusTopics:
            [
                "Tổng ôn từ vựng dễ bẫy & Kanji N2",
                "Ngữ pháp sắc thái & liên kết đoạn văn N2",
                "Chiến lược đọc hiểu bài dài & tổng hợp N2",
                "Nghe hiểu tổng hợp và phản xạ tức thời N2",
            ],
            avoidTopics:
            [
                "Ôn lan man kiến thức N1 khi N2 chưa đạt độ ổn định",
            ],
            additionalInstructions: "Ưu tiên lấp đầy kỹ năng có điểm Placement thấp nhất, duy trì luyện Đọc và Nghe cường độ cao."),

        // =====================================================================
        // KANKEN (10-kyu – 5-kyu): Kanji + Writing
        // =====================================================================
        CreateKankenSet(
            levelCode: "10-KYU",
            displayName: "Kanken 10-kyu (10級)",
            description: "Nắm chắc 80 chữ Hán nền tảng lớp 1 (thiên nhiên, con số, sinh hoạt) — đọc chuẩn và viết đúng thứ tự nét.",
            kanjiWeight: 50, writingWeight: 50,
            kanjiTarget: 70, writingTarget: 65,
            goalCriteria:
            [
                "Đọc chính xác âm Kun/On thông dụng của toàn bộ 80 chữ Hán cơ bản chuẩn Kanken 10-kyu.",
                "Viết tay đúng thứ tự nét, đủ nét và cân đối khung chữ các chữ Hán nền tảng 10-kyu.",
                "Điền đúng chữ Hán tương ứng với cách đọc Hiragana trong câu ngắn đời sống hằng ngày.",
                "Đạt ổn định từ 70% trở lên phần Đọc và 65% trở lên phần Viết tay Kanken 10-kyu.",
            ],
            focusTopics: ["80 chữ Hán nền tảng Kanken 10-kyu", "Quy tắc thứ tự nét cơ bản", "Đọc âm Kun/On và từ ghép sơ cấp"],
            avoidTopics: ["Chữ Hán nhiều nét cấp 7-kyu trở lên"],
            additionalInstructions: "Ưu tiên luyện nhận diện mặt chữ đi kèm luyện viết tay chuẩn bút thuận ngay từ những ngày đầu."),

        CreateKankenSet(
            levelCode: "9-KYU",
            displayName: "Kanken 9-kyu (9級)",
            description: "Mở rộng 160 chữ Hán đời sống, mùa vụ và trường học chuẩn Kanken 9-kyu; viết đúng chữ trong từ ghép 2 chữ.",
            kanjiWeight: 50, writingWeight: 50,
            kanjiTarget: 70, writingTarget: 65,
            goalCriteria:
            [
                "Đọc trôi chảy âm On/Kun và nghĩa của nhóm 160 chữ Hán trọng tâm cấp Kanken 9-kyu.",
                "Viết tay chính xác chữ Hán không nhìn mẫu khi cho gợi ý Hiragana và ngữ cảnh câu.",
                "Phân biệt các cặp chữ dễ nhầm về bộ thủ và cách đọc trong nhóm Kanken 10-kyu – 9-kyu.",
                "Đạt ổn định từ 70% phần Đọc Hán tự và 65% phần Viết tay ở cấp 9-kyu.",
            ],
            focusTopics: ["160 chữ Hán đời sống & mùa vụ 9-kyu", "Từ ghép 2 chữ Hán phổ biến", "Luyện viết tay theo câu ngữ cảnh"],
            avoidTopics: ["Từ ghép Hán Nhật chuyên ngành cấp cao"],
            additionalInstructions: "Tăng cường luyện viết tay theo cặp từ vựng nếu điểm Writing Placement thấp hơn 65%."),

        CreateKankenSet(
            levelCode: "8-KYU",
            displayName: "Kanken 8-kyu (8級)",
            description: "Chinh phục 200 chữ Hán học tập, di chuyển và xã hội cơ bản chuẩn Kanken 8-kyu; nâng độ chính xác phần viết.",
            kanjiWeight: 45, writingWeight: 55,
            kanjiTarget: 70, writingTarget: 70,
            goalCriteria:
            [
                "Đọc chính xác từ ghép 2–3 chữ Hán và cụm từ cố định trọng tâm của Kanken 8-kyu.",
                "Viết tay đúng nét móc, nét phẩy và bộ thủ cho nhóm 200 chữ Hán cấp 8-kyu.",
                "Nhận biết bộ thủ để phân biệt các chữ có phần biểu âm giống nhau.",
                "Duy trì tỷ lệ đúng từ 70% trở lên ở cả Đọc Hán tự và Viết tay Kanken 8-kyu.",
            ],
            focusTopics: ["200 chữ Hán học tập & di chuyển 8-kyu", "Bộ thủ và cấu trúc trái–phải / trên–dưới", "Chuyển đổi Hiragana sang Kanji trong câu"],
            avoidTopics: ["Học thuộc rời rạc không gắn ngữ cảnh"],
            additionalInstructions: "Dành 55% thời lượng cho kỹ năng viết tay và phân tích bộ thủ để tránh lỗi sai nét nhỏ."),

        CreateKankenSet(
            levelCode: "7-KYU",
            displayName: "Kanken 7-kyu (7級)",
            description: "Làm chủ 202 chữ Hán học thuật và hành động xã hội cấp Kanken 7-kyu; tránh bẫy chữ đồng âm dị nghĩa.",
            kanjiWeight: 45, writingWeight: 55,
            kanjiTarget: 75, writingTarget: 70,
            goalCriteria:
            [
                "Đọc hiểu chính xác từ vựng Hán tự học thuật, hành động xã hội chuẩn Kanken 7-kyu.",
                "Viết tay đúng chữ Hán đồng âm khác nghĩa dựa trên ngữ cảnh câu thực tế.",
                "Phân tích đúng nghĩa Hán Việt và bộ thủ để mở rộng vốn từ ghép 7-kyu.",
                "Đạt từ 75% phần Đọc Hán tự và 70% phần Viết tay ở bài kiểm tra cấp 7-kyu.",
            ],
            focusTopics: ["202 chữ Hán học thuật & xã hội 7-kyu", "Phân biệt chữ đồng âm dị nghĩa (同音異字)", "Luyện viết từ ghép nâng cao"],
            avoidTopics: ["Bỏ qua phần kiểm tra lại nét chấm/móc khi viết tay"],
            additionalInstructions: "Ưu tiên bài học phân biệt chữ đồng âm và tăng số lượt luyện viết nếu điểm Writing chưa đạt 70%."),

        CreateKankenSet(
            levelCode: "6-KYU",
            displayName: "Kanken 6-kyu (6級)",
            description: "Thành thạo 193 chữ Hán công việc, môi trường và kinh tế cấp Kanken 6-kyu; chuẩn hóa tốc độ đọc – viết.",
            kanjiWeight: 45, writingWeight: 55,
            kanjiTarget: 75, writingTarget: 70,
            goalCriteria:
            [
                "Đọc chính xác thuật ngữ công việc, kinh tế và môi trường thuộc nhóm 193 chữ Kanken 6-kyu.",
                "Viết tay trọn vẹn từ ghép Hán tự nhiều nét với cấu trúc cân đối, không thiếu nét phụ.",
                "Phân biệt nhanh các chữ có hình dạng gần giống nhau và các âm đọc ngoại lệ.",
                "Đạt ngưỡng từ 75% phần Đọc và 70% phần Viết tay cấp Kanken 6-kyu.",
            ],
            focusTopics: ["193 chữ Hán công việc, kinh tế & môi trường 6-kyu", "Chữ nhiều nét & cấu trúc phức hợp", "Ôn từ ghép và viết tay không nhìn mẫu"],
            avoidTopics: ["Viết nhanh ẩu dẫn đến sai nét cơ bản"],
            additionalInstructions: "Phân bổ xen kẽ bài đọc từ ghép với bài thực hành viết tay theo ngữ cảnh công việc."),

        CreateKankenSet(
            levelCode: "5-KYU",
            displayName: "Kanken 5-kyu (5級)",
            description: "Hoàn thiện trọn bộ 1.026 chữ Kyōiku Kanji với 191 chữ nghị luận, cải tiến và văn bản chính thức chuẩn Kanken 5-kyu.",
            kanjiWeight: 45, writingWeight: 55,
            kanjiTarget: 75, writingTarget: 75,
            goalCriteria:
            [
                "Đọc chính xác toàn bộ nhóm chữ nghị luận, hành chính và cải tiến chuẩn Kanken 5-kyu.",
                "Viết tay thành thạo các chữ Hán nhiều nét trong văn bản chính thức và từ ghép bốn chữ cơ bản.",
                "Kiểm soát tốt lỗi nhầm chữ đồng âm, đồng nghĩa và lỗi nét móc/phẩy trong bài thi 5-kyu.",
                "Đạt ổn định từ 75% trở lên ở cả hai phần Đọc Hán tự và Viết tay Kanken 5-kyu.",
            ],
            focusTopics: ["191 chữ Hán nghị luận & văn bản chính thức 5-kyu", "Tổng ôn hệ thống chữ đồng âm & gần nét", "Chiến lược phân bổ thời gian đọc – viết Kanken 5-kyu"],
            avoidTopics: ["Ôn dàn trải không tập trung nhóm chữ hay sai"],
            additionalInstructions: "Ưu tiên tăng cường luyện viết tay Kanji ở phần yếu nhất và tổng ôn trọn bộ 5-kyu cuối chặng."),

        // =====================================================================
        // JSST (LV1-3 – LV9-10): Listening + Speaking
        // =====================================================================
        CreateJsstSet(
            levelCode: "LV1-3",
            displayName: "JSST LV1-3 (Sơ cấp)",
            description: "Xây phản xạ nghe – nói sinh tồn hằng ngày (chào hỏi, gọi món, hỏi đường, giới thiệu bản thân) đạt chuẩn JSST LV1-3.",
            listeningWeight: 40, speakingWeight: 60,
            listeningTarget: 70, speakingTarget: 65,
            goalCriteria:
            [
                "Nghe hiểu câu hỏi ngắn, tốc độ chậm và nắm đúng từ khóa trong hội thoại đời sống cơ bản.",
                "Phản xạ trả lời được câu tiếng Nhật hoàn chỉnh bằng thể lịch sự です/ます trong 15 giây.",
                "Thực hiện tốt các tình huống sinh tồn: tự giới thiệu, gọi món, mua sắm, hẹn lịch và hỏi đường.",
                "Phát âm rõ ràng nguyên âm, trường âm cơ bản và đạt từ 65% trở lên phần Nói phản xạ LV1-3.",
            ],
            focusTopics: ["Tự giới thiệu & chào hỏi tự nhiên", "Gọi món, mua sắm & hỏi đường hằng ngày", "Phản xạ câu ngắn thể です/ます"],
            avoidTopics: ["Kính ngữ doanh nghiệp quá phức tạp"],
            additionalInstructions: "Ưu tiên 60% bài luyện nói phản xạ câu ngắn trọn vẹn kết hợp 40% nghe bắt từ khóa."),

        CreateJsstSet(
            levelCode: "LV4-6",
            displayName: "JSST LV4-6 (Sơ trung cấp)",
            description: "Phát triển hội thoại mạch lạc 2–4 câu: kể trải nghiệm, giải thích lý do và xử lý tình huống quen thuộc chuẩn JSST LV4-6.",
            listeningWeight: 40, speakingWeight: 60,
            listeningTarget: 70, speakingTarget: 70,
            goalCriteria:
            [
                "Nghe hiểu chi tiết thay đổi lịch hẹn, trải nghiệm cá nhân và yêu cầu thông thường ở tốc độ tự nhiên.",
                "Trình bày được đoạn trả lời 2–4 câu có liên kết nguyên nhân – kết quả và cảm nhận cá nhân.",
                "Mở lời lịch sự khi nhờ vả, xin phép, thay đổi lịch hẹn hoặc đưa gợi ý trong đời sống.",
                "Đạt ổn định từ 70% trở lên ở cả hai kỹ năng Nghe hiểu và Nói phản xạ JSST LV4-6.",
            ],
            focusTopics: ["Kể trải nghiệm quá khứ & nêu cảm nhận", "Xin phép, đổi lịch & giải thích lý do lịch sự", "Nghe hiểu từ nối chuyển ý trong hội thoại"],
            avoidTopics: ["Trả lời cụt lủn 1 cụm từ thiếu động từ"],
            additionalInstructions: "Tăng cường luyện nói theo cấu trúc 3 bước (xác nhận → trả lời chính → mở rộng lý do)."),

        CreateJsstSet(
            levelCode: "LV7-8",
            displayName: "JSST LV7-8 (Trung cấp)",
            description: "Làm chủ giao tiếp công sở, báo cáo tiến độ (報連相), xử lý sự cố khách hàng và nêu quan điểm mạch lạc chuẩn JSST LV7-8.",
            listeningWeight: 35, speakingWeight: 65,
            listeningTarget: 75, speakingTarget: 70,
            goalCriteria:
            [
                "Nghe hiểu chính xác yêu cầu công việc, góp ý khách hàng và ý chính thảo luận trong cuộc họp.",
                "Sử dụng đúng kính ngữ thực chiến khi báo cáo tiến độ, xin lỗi khách hàng và đề xuất giải pháp.",
                "Trình bày quan điểm cá nhân rõ ràng kèm ít nhất 1–2 lý do thuyết phục bằng tiếng Nhật tự nhiên.",
                "Đạt từ 75% phần Nghe hiểu tình huống và 70% phần Nói phản xạ trung cấp JSST LV7-8.",
            ],
            focusTopics: ["Giao tiếp công sở & báo cáo 報連相", "Kính ngữ xử lý sự cố khách hàng", "Trình bày quan điểm & đề xuất cải tiến"],
            avoidTopics: ["Lẫn lộn thể suồng sã khi đóng vai với cấp trên/khách hàng"],
            additionalInstructions: "Dành 65% thời lượng rèn phản xạ nói công việc và kính ngữ; ưu tiên kỹ năng thấp điểm hơn sau Placement."),

        CreateJsstSet(
            levelCode: "LV9-10",
            displayName: "JSST LV9-10 (Cao cấp)",
            description: "Hoàn thiện năng lực thuyết trình chiến lược, đàm phán đối tác và tranh luận đa chiều bằng kính ngữ cao cấp chuẩn JSST LV9-10.",
            listeningWeight: 35, speakingWeight: 65,
            listeningTarget: 80, speakingTarget: 75,
            goalCriteria:
            [
                "Nghe hiểu trọn vẹn bài phát biểu chiến lược, đàm phán điều khoản và tọa đàm chuyên môn tốc độ bản xứ.",
                "Lập luận chặt chẽ hai chiều (ưu điểm – thách thức – kết luận) về các chủ đề xã hội và doanh nghiệp.",
                "Vận dụng linh hoạt kính ngữ cao cấp để từ chối mềm mỏng, thương lượng và thuyết phục đối tác.",
                "Duy trì độ trôi chảy, ngữ điệu tự nhiên và đạt từ 75%–80% ở bài đánh giá JSST LV9-10.",
            ],
            focusTopics: ["Thuyết trình đề xuất chiến lược (Business Pitch)", "Đàm phán điều khoản & từ chối bằng kính ngữ cao cấp", "Tranh luận đa chiều & giao tiếp liên văn hóa"],
            avoidTopics: ["Diễn đạt vòng vo thiếu luận điểm rõ ràng"],
            additionalInstructions: "Tập trung sâu vào cấu trúc lập luận logic, tốc độ phản xạ cao và mô phỏng phỏng vấn trọn vẹn JSST LV9-10."),
    ];

    private static LearningPathCriteriaSet CreateSet(
        string starting,
        string goal,
        string description,
        int vocabWeight,
        int kanjiWeight,
        int grammarWeight,
        int readingWeight,
        int listeningWeight,
        List<string> goalCriteria,
        List<LearningPathSectionSkillCriteria> sectionSkillCriteria,
        List<string> focusTopics,
        List<string> avoidTopics,
        string additionalInstructions) => new()
    {
        StartingLevelCode = starting,
        GoalLevelCode = goal,
        GoalDescription = description,
        GoalCriteria = goalCriteria,
        SectionSkillCriteria = sectionSkillCriteria,
        AdminSkillWeightInfluencePercent = 30,
        VocabularyWeightPercent = vocabWeight,
        KanjiWeightPercent = kanjiWeight,
        GrammarWeightPercent = grammarWeight,
        ReadingWeightPercent = readingWeight,
        ListeningWeightPercent = listeningWeight,
        WritingWeightPercent = 0,
        SpeakingWeightPercent = 0,
        FocusTopics = focusTopics,
        AvoidTopics = avoidTopics,
        AdditionalInstructions = additionalInstructions,
    };

    private static LearningPathCriteriaSet CreateKankenSet(
        string levelCode,
        string displayName,
        string description,
        int kanjiWeight,
        int writingWeight,
        int kanjiTarget,
        int writingTarget,
        List<string> goalCriteria,
        List<string> focusTopics,
        List<string> avoidTopics,
        string additionalInstructions) => new()
    {
        StartingLevelCode = levelCode,
        GoalLevelCode = levelCode,
        GoalDescription = description,
        GoalCriteria = goalCriteria,
        SectionSkillCriteria =
        [
            new()
            {
                CertificateSectionCode = $"KANKEN_{levelCode.Replace("-", "_")}_KANJI",
                LanguageSkillCode = "KANJI",
                TargetPlacementScorePercent = kanjiTarget,
                GoalCriteria = [$"Đọc chính xác âm On/Kun, nghĩa và từ ghép trọng tâm của {displayName}."],
            },
            new()
            {
                CertificateSectionCode = $"KANKEN_{levelCode.Replace("-", "_")}_WRITING",
                LanguageSkillCode = "WRITING",
                TargetPlacementScorePercent = writingTarget,
                GoalCriteria = [$"Viết tay chuẩn thứ tự nét và đúng mặt chữ theo ngữ cảnh {displayName}."],
            },
        ],
        AdminSkillWeightInfluencePercent = 30,
        VocabularyWeightPercent = 0,
        KanjiWeightPercent = kanjiWeight,
        GrammarWeightPercent = 0,
        ReadingWeightPercent = 0,
        ListeningWeightPercent = 0,
        WritingWeightPercent = writingWeight,
        SpeakingWeightPercent = 0,
        FocusTopics = focusTopics,
        AvoidTopics = avoidTopics,
        AdditionalInstructions = additionalInstructions,
    };

    private static LearningPathCriteriaSet CreateJsstSet(
        string levelCode,
        string displayName,
        string description,
        int listeningWeight,
        int speakingWeight,
        int listeningTarget,
        int speakingTarget,
        List<string> goalCriteria,
        List<string> focusTopics,
        List<string> avoidTopics,
        string additionalInstructions) => new()
    {
        StartingLevelCode = levelCode,
        GoalLevelCode = levelCode,
        GoalDescription = description,
        GoalCriteria = goalCriteria,
        SectionSkillCriteria =
        [
            new()
            {
                CertificateSectionCode = $"JSST_{levelCode.Replace("-", "_")}_LISTENING",
                LanguageSkillCode = "LISTENING",
                TargetPlacementScorePercent = listeningTarget,
                GoalCriteria = [$"Nghe hiểu chính xác câu hỏi và bối cảnh hội thoại chuẩn {displayName}."],
            },
            new()
            {
                CertificateSectionCode = $"JSST_{levelCode.Replace("-", "_")}_SPEAKING",
                LanguageSkillCode = "SPEAKING",
                TargetPlacementScorePercent = speakingTarget,
                GoalCriteria = [$"Phản xạ nói tiếng Nhật rõ ràng, đủ ý và đúng mức lịch sự chuẩn {displayName}."],
            },
        ],
        AdminSkillWeightInfluencePercent = 30,
        VocabularyWeightPercent = 0,
        KanjiWeightPercent = 0,
        GrammarWeightPercent = 0,
        ReadingWeightPercent = 0,
        ListeningWeightPercent = listeningWeight,
        WritingWeightPercent = 0,
        SpeakingWeightPercent = speakingWeight,
        FocusTopics = focusTopics,
        AvoidTopics = avoidTopics,
        AdditionalInstructions = additionalInstructions,
    };

    private static List<LearningPathSectionSkillCriteria> BuildStandardSectionCriteria(
        string levelCode,
        int vocabTarget,
        int kanjiTarget,
        int grammarTarget,
        int readingTarget,
        int listeningTarget,
        string vocabNote,
        string kanjiNote,
        string grammarNote,
        string readingNote,
        string listeningNote) =>
    [
        new()
        {
            CertificateSectionCode = $"{levelCode}_VOCAB",
            LanguageSkillCode = "VOCABULARY",
            TargetPlacementScorePercent = vocabTarget,
            GoalCriteria = [vocabNote],
        },
        new()
        {
            CertificateSectionCode = $"{levelCode}_VOCAB",
            LanguageSkillCode = "KANJI",
            TargetPlacementScorePercent = kanjiTarget,
            GoalCriteria = [kanjiNote],
        },
        new()
        {
            CertificateSectionCode = $"{levelCode}_GRAMMAR",
            LanguageSkillCode = "GRAMMAR",
            TargetPlacementScorePercent = grammarTarget,
            GoalCriteria = [grammarNote],
        },
        new()
        {
            CertificateSectionCode = $"{levelCode}_READING",
            LanguageSkillCode = "READING",
            TargetPlacementScorePercent = readingTarget,
            GoalCriteria = [readingNote],
        },
        new()
        {
            CertificateSectionCode = $"{levelCode}_LISTENING",
            LanguageSkillCode = "LISTENING",
            TargetPlacementScorePercent = listeningTarget,
            GoalCriteria = [listeningNote],
        },
    ];
}
