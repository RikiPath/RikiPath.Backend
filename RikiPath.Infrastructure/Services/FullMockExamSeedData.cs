namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Dữ liệu seed cho 4 bộ đề Thi thử JLPT chuẩn (FullMockTest) từ N5 đến N2.
/// Mỗi đề gồm: Từ vựng, Ngữ pháp, Đọc hiểu (có đoạn văn chung ContentPassage)
/// và tự động bổ sung phần Nghe hiểu từ các câu nghe có sẵn AudioUrl cùng cấp độ trong DB.
/// </summary>
internal static class FullMockExamSeedData
{
    internal const string SeedSourceReference = "seed:jlpt-full-mock-v1";

    internal sealed record QuestionSeed(
        string QuestionText,
        string[] Options,
        int CorrectIndex,
        string Explanation,
        string Topic);

    internal sealed record ReadingPassageSeed(
        string PassageCode,
        string Title,
        string Instructions,
        string PassageText,
        QuestionSeed[] Questions);

    internal sealed record FullMockExamSeed(
        string LevelCode,
        string Title,
        string Description,
        int TimeLimitMinutes,
        string VocabSectionCode,
        string GrammarSectionCode,
        string ReadingSectionCode,
        string ListeningSectionCode,
        int VocabDurationMinutes,
        int GrammarDurationMinutes,
        int ReadingDurationMinutes,
        int ListeningDurationMinutes,
        QuestionSeed[] VocabQuestions,
        QuestionSeed[] GrammarQuestions,
        ReadingPassageSeed ReadingPassage);

    internal static readonly IReadOnlyList<FullMockExamSeed> Exams =
    [
        // ==================== JLPT N5 ====================
        new FullMockExamSeed(
            LevelCode: "N5",
            Title: "Đề thi thử JLPT N5 – Đề chuẩn số 01",
            Description: "Đề thi thử mô phỏng chuẩn JLPT N5 gồm Từ vựng, Ngữ pháp, Đọc hiểu đoạn văn ngắn và Nghe hiểu có audio chuẩn.",
            TimeLimitMinutes: 90,
            VocabSectionCode: "N5_VOCAB",
            GrammarSectionCode: "N5_GRAMMAR",
            ReadingSectionCode: "N5_READING",
            ListeningSectionCode: "N5_LISTENING",
            VocabDurationMinutes: 20,
            GrammarDurationMinutes: 20,
            ReadingDurationMinutes: 20,
            ListeningDurationMinutes: 30,
            VocabQuestions:
            [
                new(
                    "あしたの朝、はやく おきます。Từ 「あさ」 viết bằng Kanji là gì?",
                    ["朝", "昼", "夜", "夕"],
                    0,
                    "「朝」(あさ) nghĩa là buổi sáng; 昼 (ひる) là buổi trưa, 夜 (よる) là buổi tối.",
                    "Kanji & Từ vựng thời gian"),
                new(
                    "まいにち でんしゃで がっこうへ （　　　）。",
                    ["いきます", "たべます", "みます", "よみます"],
                    0,
                    "Đi tới trường bằng tàu điện dùng động từ 「いきます」(đi).",
                    "Động từ cơ bản N5"),
                new(
                    "この りんごは とても （　　　）です。",
                    ["おいしい", "ながい", "ひくい", "うるさい"],
                    0,
                    "Miêu tả quả táo ngon dùng tính từ đuôi い 「おいしい」.",
                    "Tính từ đuôi い"),
                new(
                    "つくえの うえに （　　　）が あります。かみを きります。",
                    ["はさみ", "とけい", "かさ", "くつ"],
                    0,
                    "Vật dùng để cắt giấy (かみを きります) là 「はさみ」(cái kéo).",
                    "Đồ vật hằng ngày"),
                new(
                    "きょうは あめが ふっていますから、（　　　）を もって いきます。",
                    ["かさ", "めがね", "ぼうし", "てぶくろ"],
                    0,
                    "Trời mưa (あめが ふっています) nên mang theo 「かさ」(cái ô/dù).",
                    "Thời tiết & đời sống"),
            ],
            GrammarQuestions:
            [
                new(
                    "わたしは まいあさ ７じ（　　　）おきます。",
                    ["に", "で", "を", "へ"],
                    0,
                    "Trợ từ 「に」 đi sau mốc thời gian cụ thể (7 giờ).",
                    "Trợ từ chỉ thời gian に"),
                new(
                    "としょかん（　　　）にほんごを べんきょうします。",
                    ["で", "に", "へ", "が"],
                    0,
                    "Trợ từ 「で」 chỉ địa điểm diễn ra hành động (học tại thư viện).",
                    "Trợ từ địa điểm で"),
                new(
                    "きのう ともだちと えいがを （　　　）。",
                    ["みました", "みます", "みません", "みてください"],
                    0,
                    "Có 「きのう」(hôm qua) nên chia động từ quá khứ khẳng định 「みました」.",
                    "Thì quá khứ ～ました"),
                new(
                    "ここに なまえを （　　　）ください。",
                    ["かいて", "かく", "かいた", "かきます"],
                    0,
                    "Mẫu câu yêu cầu lịch sự: Vて + ください → 書く đổi sang thể て là 「かいて」.",
                    "Mẫu câu Vてください"),
                new(
                    "にほんりょうりの なかで すしが いちばん （　　　）です。",
                    ["すき", "すく", "すいて", "すきな"],
                    0,
                    "Trước 「です」 dùng tính từ đuôi な ở dạng bỏ な: 「すきです」.",
                    "So sánh nhất & Tính từ な"),
            ],
            ReadingPassage: new ReadingPassageSeed(
                PassageCode: "SEED-N5-READ-01",
                Title: "Đoạn văn N5 · Một ngày cuối tuần của Yamada",
                Instructions: "Đọc đoạn văn sau và chọn đáp án đúng nhất cho từng câu hỏi.",
                PassageText:
                    "わたしは やまだです。まいしゅう 日ようびに ともだちの リーさんと こうえんへ いきます。" +
                    "あさ ９じに えきで あいます。それから、こうえんで テニスを します。" +
                    "ひるごはんは こうえんの ちかくの レストランで カレーを たべます。" +
                    "ごごは としょかんで にほんごの ほんを よみます。とても たのしいです。",
                Questions:
                [
                    new(
                        "やまださんは いつ ともだちと こうえんへ いきますか。",
                        ["まいしゅう 日ようび", "まいしゅう 土ようび", "まいにち", "きのう"],
                        0,
                        "Trong bài ghi: 「まいしゅう 日ようびに ともだちの リーさんと こうえんへ いきます。」",
                        "Đọc hiểu tìm thông tin thời gian"),
                    new(
                        "やまださんと リーさんは こうえんで なにを しますか。",
                        ["テニスを します", "カレーを たべます", "ほんを よみます", "えいがを みます"],
                        0,
                        "Trong bài ghi: 「こうえんで テニスを します。」(Còn ăn cà ri ở nhà hàng gần công viên).",
                        "Đọc hiểu tìm hành động"),
                    new(
                        "ごご、やまださんは どこで ほんを よみますか。",
                        ["としょかん", "こうえん", "えき", "レストラン"],
                        0,
                        "Trong bài ghi: 「ごごは としょかんで にほんごの ほんを よみます。」",
                        "Đọc hiểu tìm địa điểm"),
                ])),

        // ==================== JLPT N4 ====================
        new FullMockExamSeed(
            LevelCode: "N4",
            Title: "Đề thi thử JLPT N4 – Đề chuẩn số 01",
            Description: "Đề thi thử mô phỏng chuẩn JLPT N4 gồm Từ vựng, Ngữ pháp sơ trung cấp, Đọc hiểu thông báo/email ngắn và Nghe hiểu có audio.",
            TimeLimitMinutes: 115,
            VocabSectionCode: "N4_VOCAB",
            GrammarSectionCode: "N4_GRAMMAR",
            ReadingSectionCode: "N4_READING",
            ListeningSectionCode: "N4_LISTENING",
            VocabDurationMinutes: 25,
            GrammarDurationMinutes: 30,
            ReadingDurationMinutes: 25,
            ListeningDurationMinutes: 35,
            VocabQuestions:
            [
                new(
                    "あしたの かいぎの じかんを （　　　）ください。",
                    ["れんらくして", "うんてんして", "せんたくして", "しょうかいして"],
                    0,
                    "「れんらくする」(連絡する) nghĩa là liên lạc / thông báo thời gian cuộc họp.",
                    "Danh động từ する N4"),
                new(
                    "この みちは くるまが おおくて （　　　）ですから、きを つけて ください。",
                    ["きけん", "あんぜん", "しんせつ", "べんり"],
                    0,
                    "Nhiều xe cộ nên nguy hiểm → 「きけん」(危険).",
                    "Tính từ đuôi な N4"),
                new(
                    "でんしゃの なかに かさを （　　　）しまいました。",
                    ["わすれて", "おぼえて", "さがして", "ひらいて"],
                    0,
                    "Lỡ để quên ô trên tàu điện: 「わすれて しまいました」(để quên mất).",
                    "Động từ N4"),
                new(
                    "にほんごの じしょを （　　　）から、かんじを しらべました。",
                    ["かりて", "かして", "あげて", "もらって"],
                    0,
                    "Mượn từ điển tiếng Nhật để tra Kanji dùng 「かりる」(mượn) → 「かりて」.",
                    "Cho nhận & vay mượn"),
                new(
                    "あめが やんだので、そらに きれいな （　　　）が でました。",
                    ["にじ", "ゆき", "かぜ", "くも"],
                    0,
                    "Sau khi mưa tạnh, trên trời xuất hiện cầu vồng → 「にじ」(虹).",
                    "Từ vựng thiên nhiên N4"),
            ],
            GrammarQuestions:
            [
                new(
                    "にほんへ いく まえに、すこし にほんごを べんきょうして （　　　）たいです。",
                    ["おき", "あり", "しまい", "み"],
                    0,
                    "「Vておく」 diễn tả làm chuẩn bị sẵn trước một việc gì đó → 「べんきょうして おきたいです」.",
                    "Mẫu câu Vておく"),
                new(
                    "ねつが あるので、きょうは はやく （　　　）ほうが いいですよ。",
                    ["ねた", "ねる", "ねて", "ねない"],
                    0,
                    "Khuyên nên làm gì dùng 「Vた + ほうがいい」 → 「ねた ほうがいい」.",
                    "Mẫu câu khuyên nhủ Vたほうがいい"),
                new(
                    "あした テストが あるので、こんばん （　　　）なければ なりません。",
                    ["べんきょうし", "べんきょうする", "べんきょうした", "べんきょうして"],
                    0,
                    "Phải làm gì: thể ない bỏ い + ければなりません → する thành しなければなりません.",
                    "Mẫu câu bắt buộc ～なければなりません"),
                new(
                    "まどが （　　　）いますよ。さむいから しめましょうか。",
                    ["あいて", "あけて", "あき", "あけ"],
                    0,
                    "Trạng thái cửa sổ đang mở sẵn dùng tự động từ 「あく」 + ている → 「あいています」.",
                    "Tự động từ & Tha động từ"),
                new(
                    "せんせいに さくぶんを （　　　）いただきました。",
                    ["なおして", "なおされて", "なおさせて", "なおす"],
                    0,
                    "Nhận được sự giúp đỡ từ người trên (thầy cô): 「Vていただく」 → 「なおして いただきました」.",
                    "Kính ngữ cho nhận Vていただく"),
            ],
            ReadingPassage: new ReadingPassageSeed(
                PassageCode: "SEED-N4-READ-01",
                Title: "Đoạn văn N4 · Thông báo chuyến tham quan nhà máy",
                Instructions: "Đọc thông báo sau và trả lời các câu hỏi bên dưới.",
                PassageText:
                    "がくせいの みなさんへ\n" +
                    "来しゅうの 金ようび（１０がつ １５にち）に じどうしゃの こうじょうへ けんがくに いきます。" +
                    "あさ ８じ ３０ぷんに がっこうの まえに あつまって ください。バスは ８じ ４５ふんに しゅっぱつします。" +
                    "ひるごはんは こうじょうの しょくどうで たべますから、おべんとうは いりません。" +
                    "ただし、のみものと メモちょうを わすれないで もって きて ください。" +
                    "あめが ふっても いきます。",
                Questions:
                [
                    new(
                        "がくせいは なんじに がっこうの まえに あつまらなければ なりませんか。",
                        ["８じ ３０ぷん", "８じ ４５ふん", "１０じ １５ふん", "ひるごはんの じかん"],
                        0,
                        "Thông báo ghi: 「あさ ８じ ３０ぷんに がっこうの まえに あつまって ください。」 (8:45 là giờ xe buýt khởi hành).",
                        "Đọc hiểu thông báo thời gian"),
                    new(
                        "もって いかなくても いい ものは どれですか。",
                        ["おべんとう", "のみもの", "メモちょう", "かばん"],
                        0,
                        "Thông báo ghi: 「おべんとうは いりません」(Không cần mang cơm hộp vì ăn ở căng-tin nhà máy).",
                        "Đọc hiểu điều kiện miễn trừ"),
                    new(
                        "あめが ふったら、どう しますか。",
                        ["よていどおり こうじょうへ いきます", "けんがくは ちゅうしに なります", "がっこうで じゅぎょうを します", "つぎの しゅうに へんこうします"],
                        0,
                        "Câu cuối ghi: 「あめが ふっても いきます。」(Dù trời mưa vẫn đi bình thường).",
                        "Đọc hiểu cấu trúc ～ても"),
                ])),

        // ==================== JLPT N3 ====================
        new FullMockExamSeed(
            LevelCode: "N3",
            Title: "Đề thi thử JLPT N3 – Đề chuẩn số 01",
            Description: "Đề thi thử mô phỏng chuẩn JLPT N3 gồm Từ vựng, Ngữ pháp trung cấp, Đọc hiểu văn bản công sở và Nghe hiểu có audio chuẩn.",
            TimeLimitMinutes: 140,
            VocabSectionCode: "N3_VOCAB",
            GrammarSectionCode: "N3_GRAMMAR",
            ReadingSectionCode: "N3_READING",
            ListeningSectionCode: "N3_LISTENING",
            VocabDurationMinutes: 30,
            GrammarDurationMinutes: 35,
            ReadingDurationMinutes: 35,
            ListeningDurationMinutes: 40,
            VocabQuestions:
            [
                new(
                    "新しいプロジェクトの成功に向けて、チーム全員で（　　　）する必要がある。",
                    ["協力", "競争", "反対", "中止"],
                    0,
                    "「協力」(きょうりょく: hợp tác) phù hợp nhất với ngữ cảnh cả nhóm cùng hướng tới thành công dự án.",
                    "Từ vựng Hán tự công sở N3"),
                new(
                    "会議の資料に間違いが見つかったので、すぐに（　　　）して再提出した。",
                    ["修正", "印刷", "保存", "配達"],
                    0,
                    "Phát hiện lỗi trong tài liệu nên cần 「修正」(しゅうせい: chỉnh sửa) rồi nộp lại.",
                    "Từ vựng văn phòng N3"),
                new(
                    "このアプリは操作が簡単で、初心者にも（　　　）使いやすい。",
                    ["非常に", "めったに", "ちっとも", "まさか"],
                    0,
                    "「非常に」(ひじょうに: vô cùng, rất) đi với câu khẳng định; các phương án còn lại thường đi với phủ định hoặc nghi vấn.",
                    "Phó từ N3"),
                new(
                    "台風の影響で、本日の電車はすべて運転を（　　　）ことになった。",
                    ["見合わせる", "申し込む", "引き受ける", "打ち合わせる"],
                    0,
                    "「運転を見合わせる」 là cụm cố định nghĩa là tạm dừng vận hành tàu xe do thời tiết/sự cố.",
                    "Động từ ghép N3"),
                new(
                    "先輩のアドバイスのおかげで、ようやく問題の（　　　）が分かった。",
                    ["原因", "結果", "予定", "感想"],
                    0,
                    "Nhờ lời khuyên của tiền bối nên cuối cùng đã hiểu ra 「原因」(nguyên nhân) của vấn đề.",
                    "Danh từ N3"),
            ],
            GrammarQuestions:
            [
                new(
                    "日本へ来て３年になるが、敬語を使うのは（　　　）難しいと感じる。",
                    ["いまだに", "もうすぐ", "せっかく", "なるべく"],
                    0,
                    "「いまだに」(vẫn còn / cho đến tận bây giờ) nhấn mạnh trạng thái chưa thay đổi dù đã 3 năm.",
                    "Phó từ kết hợp ngữ pháp N3"),
                new(
                    "どんなに忙しくても、毎日３０分は日本語を勉強する（　　　）している。",
                    ["ように", "ことに", "ために", "そうに"],
                    0,
                    "「Vる + ようにしている」 diễn tả sự cố gắng duy trì thói quen hằng ngày.",
                    "Mẫu câu ～ようにしている"),
                new(
                    "部長の説明を聞いた（　　　）、今後のスケジュールを決めたいと思います。",
                    ["うえで", "うちに", "あいだに", "わりに"],
                    0,
                    "「Vた + うえで」 nghĩa là sau khi làm xong bước A thì mới tiến hành bước B.",
                    "Mẫu câu ～たうえで"),
                new(
                    "このレストランは値段が安い（　　　）、料理がとてもおいしい。",
                    ["わりに", "せいで", "おかげで", "くせに"],
                    0,
                    "「わりに」 diễn tả sự tương phản bất ngờ so với mức giá (tuy giá rẻ nhưng món ăn lại rất ngon).",
                    "Mẫu câu ～わりに"),
                new(
                    "明日のプレゼンの準備で、ゆうべは一睡もできなかった（　　　）、今日はとても眠い。",
                    ["ため", "はず", "わけ", "つもり"],
                    0,
                    "「ため」 chỉ nguyên nhân – kết quả (vì tối qua không chợp mắt được chút nào nên hôm nay rất buồn ngủ).",
                    "Mẫu câu nguyên nhân ～ため"),
            ],
            ReadingPassage: new ReadingPassageSeed(
                PassageCode: "SEED-N3-READ-01",
                Title: "Đoạn văn N3 · Làm việc từ xa và giao tiếp trong nhóm",
                Instructions: "Đọc đoạn văn sau và chọn phương án đúng nhất cho từng câu hỏi.",
                PassageText:
                    "最近、在宅勤務を取り入れる会社が増えている。通勤時間がなくなるため、家族との時間や勉強時間を増やせるという利点がある。" +
                    "一方で、同じ部屋で働かないため、ちょっとした相談がしにくくなり、連絡不足によるミスが起きやすいという課題も指摘されている。" +
                    "そのため、私の部署では毎朝１０分だけオンラインで顔を合わせ、その日の予定と困っていることを共有する時間を設けた。" +
                    "短い時間でも毎日話すことで、安心して質問できるようになり、業務の進み具合も以前よりスムーズになった。",
                Questions:
                [
                    new(
                        "文章によると、在宅勤務の課題として挙げられているものはどれか。",
                        ["ちょっとした相談がしにくく、連絡不足のミスが起きやすいこと", "通勤時間が長くなって疲れること", "家族との時間が減ってしまうこと", "パソコンの操作が難しくなること"],
                        0,
                        "Đoạn văn nêu rõ: 「ちょっとした相談がしにくくなり、連絡不足によるミスが起きやすいという課題も指摘されている。」",
                        "Đọc hiểu ý chính & vấn đề"),
                    new(
                        "筆者の部署では、課題を解決するために何をしているか。",
                        ["毎朝１０分間オンラインで予定や困りごとを共有している", "在宅勤務をすべて禁止にした", "毎週金曜日に長い会議を開いている", "メールだけで連絡するように決めた"],
                        0,
                        "Trong bài ghi: 「毎朝１０分だけオンラインで顔を合わせ、その日の予定と困っていることを共有する時間を設けた。」",
                        "Đọc hiểu giải pháp"),
                    new(
                        "その取り組みの結果、どうなったか。",
                        ["質問しやすくなり、業務の進行もスムーズになった", "会議が増えて仕事が遅れるようになった", "連絡不足のミスがさらに増えた", "出社する人がいなくなった"],
                        0,
                        "Câu cuối ghi: 「安心して質問できるようになり、業務の進み具合も以前よりスムーズになった。」",
                        "Đọc hiểu kết quả"),
                ])),

        // ==================== JLPT N2 ====================
        new FullMockExamSeed(
            LevelCode: "N2",
            Title: "Đề thi thử JLPT N2 – Đề chuẩn số 01",
            Description: "Đề thi thử mô phỏng chuẩn JLPT N2 gồm Từ vựng học thuật/doanh nghiệp, Ngữ pháp trung-cao cấp và Đọc hiểu lập luận.",
            TimeLimitMinutes: 155,
            VocabSectionCode: "N2_VOCAB",
            GrammarSectionCode: "N2_GRAMMAR",
            ReadingSectionCode: "N2_READING",
            ListeningSectionCode: "N2_LISTENING",
            VocabDurationMinutes: 35,
            GrammarDurationMinutes: 35,
            ReadingDurationMinutes: 40,
            ListeningDurationMinutes: 45,
            VocabQuestions:
            [
                new(
                    "新しい制度を導入するにあたっては、現場の意見を十分に（　　　）必要がある。",
                    ["把握する", "放棄する", "省略する", "消耗する"],
                    0,
                    "「把握する」(はあくする: nắm bắt đầy đủ) phù hợp với ngữ cảnh lắng nghe/nắm bắt ý kiến thực tế trước khi áp dụng quy chế mới.",
                    "Động từ Hán tự N2"),
                new(
                    "予算に限りがあるため、優先順位をつけて計画を（　　　）進めることにした。",
                    ["段階的に", "偶然に", "感情的に", "一方的に"],
                    0,
                    "「段階的に」(từng bước, theo giai đoạn) phù hợp khi ngân sách có hạn và cần xếp thứ tự ưu tiên.",
                    "Phó từ/tính từ đuôi な N2"),
                new(
                    "顧客からの信頼を（　　　）ため、品質管理体制を一層強化した。",
                    ["維持する", "延期する", "拒否する", "中断する"],
                    0,
                    "「信頼を維持する」(duy trì lòng tin của khách hàng) là cách kết hợp từ chuẩn N2.",
                    "Collocation N2"),
                new(
                    "彼の提案は一見良さそうに見えるが、実現には多くの課題が残っており、まだ（　　　）とは言えない。",
                    ["現実的", "消極的", "一時的", "個人的"],
                    0,
                    "Còn nhiều thách thức để thực hiện nên chưa thể nói là 「現実的」(mang tính thực tế/khả thi).",
                    "Tính từ đuôi 的 N2"),
                new(
                    "会議の議事録は、決定事項が誰の目にも分かるように（　　　）にまとめるべきだ。",
                    ["簡潔", "複雑", "曖昧", "慎重"],
                    0,
                    "Biên bản cuộc họp nên tóm tắt 「簡潔」(súc tích, ngắn gọn rõ ràng) để ai đọc cũng nắm được nội dung quyết định.",
                    "Từ vựng doanh nghiệp N2"),
            ],
            GrammarQuestions:
            [
                new(
                    "この調査結果（　　　）、若年層のオンライン学習利用率が急増していることが明らかになった。",
                    ["によると", "にかかわらず", "にくらべて", "にしたがって"],
                    0,
                    "「～によると」 trích dẫn nguồn thông tin/kết quả khảo sát.",
                    "Mẫu câu trích dẫn N2"),
                new(
                    "経験の有無（　　　）、意欲のある方であればどなたでも応募できます。",
                    ["を問わず", "をもとに", "をめぐって", "を通じて"],
                    0,
                    "「～を問わず」(không phân biệt / bất kể) thường đi với cặp đối lập như 有無, 年齢, 性別.",
                    "Mẫu câu ～を問わず"),
                new(
                    "今回のトラブルは確認ミスによるものだが、システム側の設計にも問題がない（　　　）。",
                    ["わけではない", "ほかはない", "にすぎない", "とは限らない"],
                    0,
                    "「～ないわけではない」(không hẳn là không có) diễn tả sự phủ định một phần một cách khách quan.",
                    "Mẫu câu phủ định một phần N2"),
                new(
                    "AI技術が発展する（　　　）、人間には創造力や対話力がますます求められるようになっている。",
                    ["につれて", "にかけて", "にあたって", "に際して"],
                    0,
                    "「Vる + につれて」 diễn tả sự biến đổi song song (cùng với sự phát triển của AI thì...).",
                    "Mẫu câu biến đổi ～につれて"),
                new(
                    "何度注意しても同じミスを繰り返すのでは、担当を外れてもらう（　　　）。",
                    ["ほかはない", "に違いない", "わけがない", "ことはない"],
                    0,
                    "「Vる + ほかはない」(không còn cách nào khác ngoài việc...) diễn tả phương án bắt buộc cuối cùng.",
                    "Mẫu câu ～ほかはない"),
            ],
            ReadingPassage: new ReadingPassageSeed(
                PassageCode: "SEED-N2-READ-01",
                Title: "Đoạn văn N2 · Giá trị của việc học ngoại ngữ trong kỷ nguyên dịch máy",
                Instructions: "Đọc đoạn văn sau và chọn đáp án phù hợp nhất với nội dung bài viết.",
                PassageText:
                    "自動翻訳ツールの精度が飛躍的に向上した現在、「わざわざ時間をかけて外国語を学ぶ必要があるのか」という疑問をよく耳にする。" +
                    "確かに、定型的なメールの作成や簡単な旅行会話であれば、機械翻訳で十分に用が足りる場面が増えている。" +
                    "しかし、相手との信頼関係を築く交渉の場や、言葉の裏にある微妙なニュアンスをくみ取る場面では、依然として自分の言葉で直接伝える力がかかせない。" +
                    "さらに、外国語を学ぶ過程そのものが、異なる文化や価値観への理解を深め、自分の視野を広げる貴重な機会にもなるのである。",
                Questions:
                [
                    new(
                        "筆者は自動翻訳ツールについてどのように評価しているか。",
                        ["定型的なメールや簡単な旅行会話では十分に役立つ場面が増えている", "まだ精度が低いため実務ではまったく使えない", "交渉の場でも人間の代わりに信頼関係を築ける", "外国語学習の必要性を完全になくした"],
                        0,
                        "Đoạn văn công nhận: 「定型的なメールの作成や簡単な旅行会話であれば、機械翻訳で十分に用が足りる場面が増えている。」",
                        "Đọc hiểu thái độ tác giả"),
                    new(
                        "筆者が「自分の言葉で直接伝える力」が依然として必要だと考える場面はどれか。",
                        ["信頼関係を築く交渉や、微妙なニュアンスをくみ取る場面", "定型的な業務メールを一斉送信する場面", "海外旅行で簡単な買い物をするとき", "単語の意味を辞書で調べるとき"],
                        0,
                        "Trong bài ghi: 「相手との信頼関係を築く交渉の場や、言葉の裏にある微妙なニュアンスをくみ取る場面では、依然として自分の言葉で直接伝える力がかかせない。」",
                        "Đọc hiểu luận điểm chính"),
                    new(
                        "この文章の主旨として最も適切なものはどれか。",
                        ["翻訳技術が進歩しても、直接伝える力や異文化理解のために外国語を学ぶ価値は大きい", "自動翻訳ツールの開発よりも語学教育を優先すべきだ", "機械翻訳を使うと文化への理解が浅くなるので避けるべきだ", "今後は旅行会話だけを学べば十分である"],
                        0,
                        "Toàn bài khẳng định: dù dịch máy tiến bộ, học ngoại ngữ vẫn có giá trị lớn trong xây dựng lòng tin, nắm bắt sắc thái tinh tế và mở rộng tầm nhìn văn hóa.",
                        "Đọc hiểu đại ý N2"),
                ])),
    ];
}
