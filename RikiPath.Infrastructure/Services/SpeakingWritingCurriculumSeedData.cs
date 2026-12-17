namespace RikiPath.Infrastructure.Services;

internal static class SpeakingWritingCurriculumSeedData
{
    public const string ProvenanceTag = "seed:speaking-writing-curriculum-v1";

    internal sealed record VocabSeed(
        string Word,
        string Reading,
        string Meaning,
        string ExampleSentence,
        string ExampleMeaning);

    internal sealed record GrammarSeed(
        string Title,
        string Structure,
        string UsageNotes,
        string ExampleSentence,
        string ExampleMeaning);

    internal sealed record QuizQuestionSeed(
        string QuestionText,
        string Explanation,
        string[] Options,
        int CorrectOptionIndex);

    internal sealed record LessonSeed(
        string SkillCode,
        string LevelCode,
        string TopicTitle,
        string TopicDescription,
        int SortOrder,
        int EstimatedMinutes,
        string Title,
        string LearningObjectives,
        string Description,
        VocabSeed[] Vocabularies,
        GrammarSeed[] Grammars,
        QuizQuestionSeed[] QuickCheckQuestions);

    internal sealed record SelfPracticePromptSeed(
        string QuestionText,
        string Explanation);

    internal sealed record SelfPracticeSetSeed(
        string SkillCode,
        string LevelCode,
        int SortOrder,
        string Title,
        string Description,
        SelfPracticePromptSeed[] Prompts);

    public static readonly LessonSeed[] Lessons =
    [
        // =========================================================================
        // SPEAKING — N5 (Cơ bản & Giao tiếp hằng ngày)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N5",
            TopicTitle: "Speaking N5 · Giao tiếp cơ bản hằng ngày",
            TopicDescription: "Các tình huống nói tiếng Nhật nền tảng: chào hỏi, giới thiệu bản thân, gọi món, mua sắm và hỏi đường.",
            SortOrder: 201,
            EstimatedMinutes: 15,
            Title: "Chào hỏi và giới thiệu bản thân (自己紹介)",
            LearningObjectives: "Chào hỏi tự nhiên theo khung giờ; giới thiệu tên, quốc tịch, nghề nghiệp và lời chào kết lịch sự.",
            Description: """
                Mục tiêu giao tiếp: Tự tin mở đầu cuộc trò chuyện khi gặp người Nhật lần đầu tại lớp học, công ty hoặc buổi giao lưu.

                Hội thoại mẫu:
                A: はじめまして。わたしはミンです。ベトナムから来ました。ITの会社で働いています。どうぞよろしくお願いします。
                B: はじめまして。佐藤です。こちらこそよろしくお願いします。

                Mẹo luyện nói:
                - Đọc rõ nhịp ngắt giữa はじめまして。/ わたしは〜です。/ どうぞよろしくお願いします。
                - Giữ âm lượng ổn định và hơi cúi đầu nhẹ khi nói よろしくお願いします.
                """,
            Vocabularies:
            [
                new("自己紹介", "じこしょうかい", "Giới thiệu bản thân", "これから自己紹介をします。", "Sau đây tôi xin giới thiệu bản thân."),
                new("出身", "しゅっしん", "Quê quán, xuất thân", "出身はベトナムのホーチミンです。", "Quê tôi ở TP. Hồ Chí Minh, Việt Nam."),
                new("会社員", "かいしゃいん", "Nhân viên công ty", "わたしはITの会社員です。", "Tôi là nhân viên công ty IT."),
            ],
            Grammars:
            [
                new("はじめまして。A は B です。", "Danh từ 1 + は + Danh từ 2 + です", "Mẫu câu nền tảng để giới thiệu tên, nghề nghiệp hoặc quốc tịch một cách lịch sự.", "はじめまして。わたしはフイです。学生です。", "Rất hân hạnh được gặp bạn. Tôi là Huy, là sinh viên."),
                new("N から来ました", "Địa danh / Quốc gia + から来ました", "Nói mình đến từ đất nước hoặc thành phố nào.", "ベトナムのハノイから来ました。", "Tôi đến từ Hà Nội, Việt Nam."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi lần đầu gặp đồng nghiệp người Nhật và muốn giới thiệu mình đến từ Việt Nam, câu nào tự nhiên nhất?",
                    "Dùng はじめまして ở đầu, kèm ～から来ました để nêu xuất thân và よろしくお願いします ở cuối.",
                    [
                        "はじめまして。ベトナムから来ました。よろしくお願いします。",
                        "さようなら。ベトナムへ行きます。",
                        "おやすみなさい。ベトナム人でした。",
                        "ありがとう。ベトナムにあります。",
                    ],
                    0),
                new(
                    "Khi đối phương nói 「よろしくお願いします」, bạn nên đáp lại câu nào để thể hiện sự lịch sự?",
                    "「こちらこそよろしくお願いします」 nghĩa là 'Chính tôi mới mong được anh/chị giúp đỡ'.",
                    [
                        "いいえ、ちがいます。",
                        "こちらこそよろしくお願いします。",
                        "どういたしまして、さようなら。",
                        "いただきます。",
                    ],
                    1),
                new(
                    "Để nói ngắn gọn 'Tôi là nhân viên công ty', câu nào đúng ngữ pháp?",
                    "Danh từ nghề nghiệp đi trực tiếp với です: わたしは会社員です。",
                    [
                        "わたしは会社員をです。",
                        "わたしは会社員にです。",
                        "わたしは会社員です。",
                        "わたしは会社員でいます。",
                    ],
                    2),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N5",
            TopicTitle: "Speaking N5 · Giao tiếp cơ bản hằng ngày",
            TopicDescription: "Các tình huống nói tiếng Nhật nền tảng: chào hỏi, giới thiệu bản thân, gọi món, mua sắm và hỏi đường.",
            SortOrder: 202,
            EstimatedMinutes: 15,
            Title: "Gọi món ăn và mua sắm cơ bản (注文・買い物)",
            LearningObjectives: "Biết gọi nhân viên, hỏi giá tiền, hỏi món gợi ý và đặt món/mua hàng rõ ràng.",
            Description: """
                Mục tiêu giao tiếp: Gọi đồ ăn tại quán hoặc mua đồ tại cửa hàng tiện lợi/siêu thị mà không bị lúng túng.

                Hội thoại mẫu:
                客: すみません。おすすめは何ですか。
                店員: こちらのラーメンが人気ですよ。
                客: じゃあ、ラーメンを一つと、お水をください。いくらですか。
                店員: 全部で950円です。

                Mẹo luyện nói:
                - Nhấn nhẹ chữ すみません khi gọi phục vụ.
                - Chú ý số đếm đồ vật cơ bản: 一つ (ひとつ), 二つ (ふたつ), 三つ (みっつ).
                """,
            Vocabularies:
            [
                new("注文", "ちゅうもん", "Gọi món, đặt hàng", "すみません、注文をお願いします。", "Xin lỗi, cho tôi gọi món ạ."),
                new("おすすめ", "おすすめ", "Món/sản phẩm gợi ý", "この店のおすすめは何ですか。", "Món gợi ý của quán này là gì ạ?"),
                new("会計", "かいけい", "Thanh toán, tính tiền", "すみません、お会計をお願いします。", "Xin lỗi, cho tôi thanh toán ạ."),
            ],
            Grammars:
            [
                new("N をください", "Danh từ + (Số lượng) + をください", "Dùng để gọi món ăn hoặc yêu cầu mua món đồ cụ thể.", "コーヒーを一つください。", "Cho tôi một ly cà phê."),
                new("N はいくらですか", "Danh từ / これ・それ・あれ + は + いくらですか", "Hỏi giá tiền của một món hàng hoặc tổng hóa đơn.", "このかばんはいくらですか。", "Chiếc túi này bao nhiêu tiền ạ?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Bạn muốn gọi 2 bát mì ramen và 1 ly trà xanh. Câu nói nào đúng?",
                    "Dùng trợ từ と để nối hai món, kèm số đếm và をください ở cuối.",
                    [
                        "ラーメンを二つとお茶を一つください。",
                        "ラーメンに二つとお茶に一つです。",
                        "ラーメンが二つとお茶が一つ行きます。",
                        "ラーメンで二つとお茶で一つします。",
                    ],
                    0),
                new(
                    "Khi ăn xong và muốn gọi nhân viên tính tiền, bạn nói thế nào?",
                    "お会計をお願いします là cách nói lịch sự và thông dụng nhất tại nhà hàng Nhật.",
                    [
                        "お名前をお願いします。",
                        "お会計をお願いします。",
                        "お元気をお願いします。",
                        "お時間をお願いします。",
                    ],
                    1),
                new(
                    "Khi muốn hỏi nhân viên xem quán có món nào ngon nhất / gợi ý, câu nào phù hợp?",
                    "おすすめは何ですか dùng để hỏi món được gợi ý.",
                    [
                        "いくらは何ですか。",
                        "どちらは食べますか。",
                        "おすすめは何ですか。",
                        "だれは人気ですか。",
                    ],
                    2),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N5",
            TopicTitle: "Speaking N5 · Giao tiếp cơ bản hằng ngày",
            TopicDescription: "Các tình huống nói tiếng Nhật nền tảng: chào hỏi, giới thiệu bản thân, gọi món, mua sắm và hỏi đường.",
            SortOrder: 203,
            EstimatedMinutes: 15,
            Title: "Hỏi đường và hỏi thời gian di chuyển (道案内・時間)",
            LearningObjectives: "Hỏi vị trí nhà ga/địa điểm, nghe hiểu chỉ dẫn rẽ trái/phải và hỏi thời gian đi bộ.",
            Description: """
                Mục tiêu giao tiếp: Tự tin hỏi đường khi di chuyển ở Nhật và xác nhận lại thời gian đi bộ/đi tàu.

                Hội thoại mẫu:
                A: すみません。新宿駅はどこですか。
                B: この道をまっすぐ行って、二つ目の角を右に曲がってください。
                A: ここから歩いて何分ぐらいかかりますか。
                B: 5分ぐらいかかります。

                Mẹo luyện nói:
                - Luyện phát âm rõ cặp phương hướng 右 (みぎ - phải) và 左 (ひだり - trái), まっすぐ (đi thẳng).
                """,
            Vocabularies:
            [
                new("まっすぐ", "まっすぐ", "Đi thẳng", "この道をまっすぐ行ってください。", "Hãy đi thẳng con đường này."),
                new("曲がる", "まがる", "Rẽ, quẹo", "次の角を左に曲がります。", "Rẽ trái ở góc đường tiếp theo."),
                new("かかる", "かかる", "Mất (thời gian / tiền bạc)", "駅まで歩いて十分ぐらいかかります。", "Đi bộ tới ga mất khoảng 10 phút."),
            ],
            Grammars:
            [
                new("N はどこですか", "Địa điểm + は + どこですか", "Hỏi vị trí của một địa điểm (ga, cửa hàng, nhà vệ sinh...).", "すみません、トイレはどこですか。", "Xin lỗi, nhà vệ sinh ở đâu ạ?"),
                new("～から～まで何分ぐらいかかりますか", "Điểm đi + から + Điểm đến + まで + (Phương tiện) + 何分ぐらいかかりますか", "Hỏi thời gian di chuyển từ nơi này đến nơi khác.", "ここから空港まで電車で何分ぐらいかかりますか。", "Từ đây đến sân bay đi tàu điện mất khoảng bao nhiêu phút?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Bạn muốn hỏi: 'Từ đây đi bộ tới nhà ga mất khoảng bao nhiêu phút?'",
                    "歩いて (đi bộ) + 何分ぐらいかかりますか (mất khoảng bao nhiêu phút).",
                    [
                        "ここから駅まで歩いて何分ぐらいかかりますか。",
                        "ここから駅で歩いて何時ですか。",
                        "ここから駅に歩いて何円ですか。",
                        "ここから駅を歩いて何人いますか。",
                    ],
                    0),
                new(
                    "Câu chỉ dẫn 「次の角を右に曲がってください」 có nghĩa là gì?",
                    "次の角 = góc đường tiếp theo, 右に曲がる = rẽ phải.",
                    [
                        "Hãy quay lại góc đường trước.",
                        "Hãy đi thẳng qua ngã tư.",
                        "Hãy rẽ phải ở góc đường tiếp theo.",
                        "Hãy rẽ trái trước nhà ga.",
                    ],
                    2),
                new(
                    "Trước khi bắt chuyện hỏi đường người lạ, từ mở đầu lịch sự nhất là gì?",
                    "すみません luôn được dùng để mở lời lịch sự khi muốn nhờ người khác.",
                    [
                        "ただいま",
                        "すみません",
                        "ごちそうさまでした",
                        "おつかれさま",
                    ],
                    1),
            ]),

        // =========================================================================
        // SPEAKING — N4 (Đời sống & Tình huống thực tế)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N4",
            TopicTitle: "Speaking N4 · Giao tiếp đời sống & xã hội",
            TopicDescription: "Giao tiếp tự nhiên trong sinh hoạt: hẹn lịch, xin đổi hẹn, nhờ vả lịch sự và chia sẻ cảm nhận.",
            SortOrder: 204,
            EstimatedMinutes: 18,
            Title: "Hẹn gặp, rủ bạn và xin đổi lịch (予定調整)",
            LearningObjectives: "Biết rủ người khác tham gia hoạt động, từ chối khéo khi bận và đề xuất thời gian thay thế.",
            Description: """
                Mục tiêu giao tiếp: Sắp xếp lịch hẹn linh hoạt, từ chối lịch sự theo phong cách người Nhật mà không gây cảm giác đột ngột.

                Hội thoại mẫu:
                A: 今度の土曜日、いっしょに映画を見に行きませんか。
                B: すみません、土曜日はちょっと都合が悪いんです。日曜日でもいいですか。
                A: はい、大丈夫ですよ。日曜日の午後二時はどうですか。

                Mẹo luyện nói:
                - Người Nhật thường dùng ちょっと + lý do nhẹ (都合が悪いんです) thay vì nói thẳng だめです.
                """,
            Vocabularies:
            [
                new("予定", "よてい", "Lịch trình, kế hoạch", "明日の午後、予定がありますか。", "Chiều mai bạn có kế hoạch gì không?"),
                new("都合", "つごう", "Sự thuận tiện (về thời gian/hoàn cảnh)", "金曜日はちょっと都合が悪いです。", "Thứ Sáu tôi hơi không tiện một chút."),
                new("変更する", "へんこうする", "Thay đổi, điều chỉnh", "集合時間を三時に変更してもいいですか。", "Tôi đổi giờ tập trung sang 3 giờ được không?"),
            ],
            Grammars:
            [
                new("V ませんか", "Động từ thể ます (bỏ ます) + ませんか", "Lời mời lịch sự rủ ai đó cùng làm việc gì.", "今晩、いっしょに晩ごはんを食べませんか。", "Tối nay bạn đi ăn tối cùng tôi nhé?"),
                new("～んですが…", "Thể thường + んですが", "Đưa ra bối cảnh hoặc lý do một cách mềm mỏng trước khi nhờ vả hay từ chối.", "急な用事ができたんですが、時間を変えてもいいですか。", "Tôi có việc đột xuất, tôi đổi giờ hẹn được không?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi bạn bận vào thứ Bảy và muốn từ chối khéo rồi gợi ý sang Chủ nhật, câu nào tự nhiên nhất?",
                    "Dùng ちょっと都合が悪いんです để từ chối mềm mỏng, sau đó đề xuất 日曜日はどうですか.",
                    [
                        "土曜日は絶対だめです。知りません。",
                        "すみません、土曜日はちょっと都合が悪いんです。日曜日はどうですか。",
                        "土曜日は行きませんから、来ないでください。",
                        "土曜日は忙しいです。さようなら。",
                    ],
                    1),
                new(
                    "Câu 「いっしょにお昼を食べませんか」 dùng trong tình huống nào?",
                    "V ませんか dùng để rủ rê / mời ai đó một cách lịch sự.",
                    [
                        "Rủ đồng nghiệp/bạn bè cùng đi ăn trưa.",
                        "Ra lệnh cho người khác phải ăn trưa.",
                        "Hỏi xem người khác đã ăn trưa chưa.",
                        "Cảm ơn vì bữa trưa ngon miệng.",
                    ],
                    0),
                new(
                    "Cụm từ 「都合がいい」 mang nghĩa nào sau đây?",
                    "都合がいい = thuận tiện (thời gian/lịch trình phù hợp).",
                    [
                        "Rất bận rộn, không thể đi được.",
                        "Thuận tiện, sắp xếp được thời gian.",
                        "Bị trễ hẹn do kẹt xe.",
                        "Quên mất cuộc hẹn.",
                    ],
                    1),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N4",
            TopicTitle: "Speaking N4 · Giao tiếp đời sống & xã hội",
            TopicDescription: "Giao tiếp tự nhiên trong sinh hoạt: hẹn lịch, xin đổi hẹn, nhờ vả lịch sự và chia sẻ cảm nhận.",
            SortOrder: 205,
            EstimatedMinutes: 18,
            Title: "Nhờ giúp đỡ và xin phép lịch sự (依頼・許可)",
            LearningObjectives: "Phân biệt mức độ lịch sự khi nhờ vả (～てくれますか / ～ていただけますか) và xin phép (～てもいいですか).",
            Description: """
                Mục tiêu giao tiếp: Nhờ thầy cô, đàn anh hoặc đồng nghiệp hỗ trợ đúng mức độ lịch sự và xin phép trước khi hành động.

                Hội thoại mẫu:
                A: すみません、この漢字の読み方を教えていただけませんか。
                B: いいですよ。「しゅっちょう」と読みます。
                A: ありがとうございます。メモを取ってもよろしいでしょうか。
                B: はい、どうぞ。

                Mẹo luyện nói:
                - Với bạn thân: ～てくれる？ / ～てもいい？
                - Với giáo viên/đồng nghiệp mới: ～ていただけませんか / ～てもよろしいでしょうか.
                """,
            Vocabularies:
            [
                new("手伝う", "てつだう", "Giúp đỡ", "荷物を運ぶのを手伝っていただけませんか。", "Anh/chị có thể giúp tôi mang hành lý được không ạ?"),
                new("確認する", "かくにんする", "Xác nhận, kiểm tra lại", "この書類を確認してもらえますか。", "Bạn có thể kiểm tra giúp tôi tài liệu này không?"),
                new("メモを取る", "めもをとる", "Ghi chép nhanh", "説明を聞きながらメモを取ってもいいですか。", "Tôi vừa nghe giải thích vừa ghi chú được không?"),
            ],
            Grammars:
            [
                new("V ていただけませんか", "Động từ thể て + いただけませんか", "Cách nhờ vả rất lịch sự với cấp trên, giáo viên hoặc người chưa thân.", "もう一度ゆっくり話していただけませんか。", "Anh/chị có thể nói chậm lại một lần nữa được không ạ?"),
                new("V てもよろしいでしょうか", "Động từ thể て + もよろしいでしょうか", "Cách xin phép trang trọng hơn ～てもいいですか.", "ここで写真を撮ってもよろしいでしょうか。", "Tôi chụp ảnh ở đây có được phép không ạ?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi nghe người Nhật nói hơi nhanh và bạn muốn nhờ họ nói chậm lại một cách lịch sự, câu nào tốt nhất?",
                    "V ていただけませんか là mẫu nhờ vả lịch sự, nhẹ nhàng.",
                    [
                        "もっとゆっくり話せ。",
                        "もう一度ゆっくり話していただけませんか。",
                        "ゆっくり話したほうがいいよ。",
                        "話さないでください。",
                    ],
                    1),
                new(
                    "Để xin phép mở cửa sổ với người lớn tuổi hoặc giáo viên, câu nào lịch sự nhất?",
                    "V てもよろしいでしょうか lịch sự hơn V てもいいですか.",
                    [
                        "窓を開けてもいい？",
                        "窓を開けてください。",
                        "窓を開けてもよろしいでしょうか。",
                        "窓を開けるつもりです。",
                    ],
                    2),
                new(
                    "Khi đồng nghiệp nhờ việc và bạn sẵn sàng giúp, câu đáp tự nhiên là gì?",
                    "はい、いいですよ / かしこまりました / 喜んで đều thể hiện sự sẵn lòng.",
                    [
                        "はい、いいですよ。何をしましょうか。",
                        "いいえ、そう思います。",
                        "すみません、はじめまして。",
                        "おつかれさまでした。",
                    ],
                    0),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N4",
            TopicTitle: "Speaking N4 · Giao tiếp đời sống & xã hội",
            TopicDescription: "Giao tiếp tự nhiên trong sinh hoạt: hẹn lịch, xin đổi hẹn, nhờ vả lịch sự và chia sẻ cảm nhận.",
            SortOrder: 206,
            EstimatedMinutes: 18,
            Title: "Kể lại trải nghiệm và nêu ý kiến cá nhân (感想・意見)",
            LearningObjectives: "Biết kể lại một ngày cuối tuần/chuyến đi mạch lạc và nêu quan điểm kèm lý do rõ ràng.",
            Description: """
                Mục tiêu giao tiếp: Không chỉ trả lời Có/Không mà biết mở rộng thành 3–4 câu có lý do và cảm nhận cá nhân.

                Hội thoại mẫu:
                A: 週末はどうでしたか。
                B: 友だちと京都へ行って、お寺を見たり、抹茶アイスを食べたりしました。人が多かったですが、とてもきれいだったので、また行きたいと思いました。

                Mẹo luyện nói:
                - Ghép cấu trúc: Hoạt động (～たり～たりしました) → Nhận xét (～ですが、～) → Lý do & mong muốn (～ので、～たいです).
                """,
            Vocabularies:
            [
                new("感想", "かんそう", "Cảm tưởng, cảm nhận", "映画を見たあとで感想を話しました。", "Sau khi xem phim, chúng tôi đã nói về cảm nhận."),
                new("経験", "けいけん", "Kinh nghiệm, trải nghiệm", "日本で生活した経験はとても役に立ちました。", "Trải nghiệm sống ở Nhật đã rất có ích."),
                new("理由", "りゆう", "Lý do", "日本語を勉強している理由を説明しました。", "Tôi đã giải thích lý do mình đang học tiếng Nhật."),
            ],
            Grammars:
            [
                new("V1 たり、V2 たりします", "Động từ thể た + り、Động từ thể た + り + します", "Liệt kê các hành động tiêu biểu (làm cái này, cái kia...).", "休みの日は本を読んだり、音楽を聞いたりします。", "Ngày nghỉ tôi đọc sách, nghe nhạc và làm vài việc khác."),
                new("～ので、～と思います", "Thể thường (N/Adj-na + な) + ので、Thể thường + と思います", "Nêu lý do khách quan rồi đưa ra ý kiến/nhận xét của bản thân.", "オンライン授業は便利なので、続けたいと思います。", "Vì lớp học trực tuyến tiện lợi nên tôi nghĩ mình muốn tiếp tục."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Chọn câu dùng đúng cấu trúc ～たり～たりします:",
                    "Động từ trước たり phải chia ở thể た (行ったり、食べたり) và kết thúc bằng します/しました.",
                    [
                        "週末は買い物をしたり、友だちに会ったりしました。",
                        "週末は買い物をするたり、友だちに会うたりしました。",
                        "週末は買い物してたり、友だちに会ってたりです。",
                        "週末は買い物した、友だちに会ったします。",
                    ],
                    0),
                new(
                    "Khi nối tính từ đuôi な (便利) với ので, cách viết/nói nào đúng?",
                    "Danh từ và tính từ đuôi な cần thêm な trước ので: 便利なので.",
                    [
                        "便利いので、毎日使っています。",
                        "便利なので、毎日使っています。",
                        "便利だので、毎日使っています。",
                        "便利のので、毎日使っています。",
                    ],
                    1),
                new(
                    "Để trả lời câu hỏi 'Tại sao bạn thích học tiếng Nhật?' một cách đầy đủ ý, cách nào tốt nhất?",
                    "Nên nêu rõ lý do + cảm nhận/mục tiêu thay vì trả lời 1 từ cụt lủn.",
                    [
                        "日本のアニメや仕事に興味があるので、日本語を勉強したいと思いました。",
                        "はい、日本語です。",
                        "昨日勉強しました。",
                        "いいえ、わかりません。",
                    ],
                    0),
            ]),

        // =========================================================================
        // SPEAKING — N3 (Chuẩn bị đi làm & Công việc thực tế)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            TopicTitle: "Speaking N3 · Giao tiếp công việc & phỏng vấn",
            TopicDescription: "Kỹ năng nói thực chiến khi xin việc và bắt đầu đi làm tại doanh nghiệp Nhật: phỏng vấn, Horenso, nghe điện thoại.",
            SortOrder: 207,
            EstimatedMinutes: 20,
            Title: "Phỏng vấn xin việc bằng tiếng Nhật (面接の基本)",
            LearningObjectives: "Trình bày trôi chảy lý do ứng tuyển (志望動機), điểm mạnh/điểm yếu và định hướng đóng góp cho công ty.",
            Description: """
                Mục tiêu giao tiếp: Trả lời tự tin các câu hỏi kinh điển khi phỏng vấn công ty Nhật (giới thiệu bản thân 1 phút, lý do ứng tuyển, thế mạnh).

                Hội thoại mẫu:
                面接官: 弊社を志望した理由を教えてください。
                応募者: 御社のチームワークを重視する文化に魅力を感じました。大学で培った問題解決力を生かして、顧客満足度の向上に貢献したいと考えております。

                Mẹo luyện nói:
                - Phân biệt: gọi công ty đối phương là 御社 (おんしゃ - khi nói), gọi công ty mình là 弊社 (へいしゃ).
                - Trả lời theo cấu trúc PREP: Kết luận → Lý do → Ví dụ cụ thể → Cam kết đóng góp.
                """,
            Vocabularies:
            [
                new("志望動機", "しぼうどうき", "Lý do ứng tuyển", "志望動機を簡潔にまとめておきましょう。", "Hãy tóm tắt ngắn gọn lý do ứng tuyển trước nhé."),
                new("長所", "ちょうしょ", "Điểm mạnh, ưu điểm", "わたしの長所は最後まで諦めずに取り組むことです。", "Điểm mạnh của tôi là nỗ lực đến cùng không bỏ cuộc."),
                new("貢献する", "こうけんする", "Đóng góp, cống hiến", "これまでの経験を生かして御社に貢献したいです。", "Tôi muốn phát huy kinh nghiệm đã có để đóng góp cho quý công ty."),
            ],
            Grammars:
            [
                new("N を生かして", "Danh từ (kinh nghiệm, kỹ năng) + を生かして", "Phát huy, tận dụng kỹ năng hoặc kinh nghiệm vào công việc.", "日本語力を生かしてブリッジSEとして働きたいです。", "Tôi muốn phát huy năng lực tiếng Nhật để làm việc với vai trò kỹ sư cầu nối."),
                new("～と考えております", "Thể thường + と考えております", "Cách nói khiêm nhường, trang trọng của ～と思っています trong phỏng vấn.", "入社後は一日も早く業務を覚えたいと考えております。", "Sau khi vào công ty, tôi dự định sẽ nắm bắt công việc càng sớm càng tốt."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi nói chuyện trực tiếp trong buổi phỏng vấn, bạn gọi công ty đang phỏng vấn mình là gì?",
                    "Khi nói (khẩu ngữ) dùng 御社 (おんしゃ); còn 貴社 (きしゃ) dùng trong văn viết (CV, email).",
                    [
                        "弊社 (へいしゃ)",
                        "御社 (おんしゃ)",
                        "自社 (じしゃ)",
                        "当社 (とうしゃ)",
                    ],
                    1),
                new(
                    "Câu 「これまでの経験を生かして貢献したいと考えております」 có sắc thái như thế nào?",
                    "Dùng ～を生かして và と考えております thể hiện sự chuyên nghiệp, khiêm tốn và rõ định hướng đóng góp.",
                    [
                        "Trang trọng, phù hợp để kết thúc câu trả lời phỏng vấn.",
                        "Thân mật, chỉ nên dùng với bạn cùng lớp.",
                        "Mang ý từ chối nhận việc.",
                        "Dùng để xin nghỉ phép.",
                    ],
                    0),
                new(
                    "Khi nhà tuyển dụng hỏi điểm yếu (短所), cách trả lời ghi điểm nhất là gì?",
                    "Nêu trung thực 1 điểm yếu nhỏ và nhấn mạnh cách bạn đang khắc phục nó.",
                    [
                        "Nói mình không có điểm yếu nào cả.",
                        "Liệt kê thật nhiều khuyết điểm nghiêm trọng.",
                        "Nêu ngắn gọn điểm yếu và nói rõ giải pháp mình đang cải thiện mỗi ngày.",
                        "Từ chối trả lời câu hỏi này.",
                    ],
                    2),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            TopicTitle: "Speaking N3 · Giao tiếp công việc & phỏng vấn",
            TopicDescription: "Kỹ năng nói thực chiến khi xin việc và bắt đầu đi làm tại doanh nghiệp Nhật: phỏng vấn, Horenso, nghe điện thoại.",
            SortOrder: 208,
            EstimatedMinutes: 20,
            Title: "Horenso: Báo cáo, liên lạc và thảo luận (報連相)",
            LearningObjectives: "Thực hành nguyên tắc 報連相 trong công ty Nhật: nói kết luận trước, nêu rõ tiến độ và chủ động hỏi ý kiến khi gặp vướng mắc.",
            Description: """
                Mục tiêu giao tiếp: Báo cáo công việc ngắn gọn, đúng trọng tâm cho quản lý/đồng nghiệp người Nhật theo chuẩn Horenso (報告・連絡・相談).

                Hội thoại mẫu:
                部下: 鈴木さん、今よろしいでしょうか。A案件の進捗をご報告します。結論から申しますと、予定どおり本日中に完了する見込みです。一点だけ確認したいことがあるのですが、ご相談してもよろしいでしょうか。
                上司: はい、どうぞ。どんな点ですか。

                Mẹo luyện nói:
                - Luôn hỏi 「今よろしいでしょうか」(Bây giờ anh/chị có tiện không?) trước khi báo cáo.
                - Dùng 「結論から申しますと…」(Nói từ kết luận trước thì…) để quản lý nắm ngay tình hình.
                """,
            Vocabularies:
            [
                new("進捗", "しんちょく", "Tiến độ công việc", "現在の進捗状況をご報告いたします。", "Tôi xin báo cáo tình hình tiến độ hiện tại."),
                new("相談", "そうだん", "Thảo luận, xin ý kiến", "仕様について一点ご相談したいことがあります。", "Tôi có một điểm muốn xin ý kiến về đặc tả."),
                new("完了", "かんりょう", "Hoàn thành, hoàn tất", "テスト作業はすでに完了しております。", "Công việc kiểm thử đã hoàn tất rồi ạ."),
            ],
            Grammars:
            [
                new("結論から申しますと、～", "結論から申しますと + Kết luận", "Mở đầu báo cáo theo kiểu Nhật: nêu kết quả/kết luận trước rồi mới giải thích chi tiết.", "結論から申しますと、納期に間に合いそうです。", "Nói từ kết luận trước thì có vẻ sẽ kịp hạn bàn giao ạ."),
                new("一点ご相談があるのですが", "一点 / 少し + ご相談があるのですが", "Mở lời lịch sự khi muốn xin lời khuyên hoặc thảo luận phương án với cấp trên.", "スケジュールについて一点ご相談があるのですが、お時間よろしいでしょうか。", "Tôi có một điểm muốn trao đổi về lịch trình, anh/chị có chút thời gian không ạ?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Ba chữ 報・連・相 (Horenso) trong văn hóa làm việc Nhật Bản là viết tắt của cụm nào?",
                    "報告 (Báo cáo) ・ 連絡 (Liên lạc) ・ 相談 (Thảo luận/xin ý kiến).",
                    [
                        "報告・連絡・相談",
                        "方法・練習・掃除",
                        "訪問・連続・送信",
                        "保険・連休・相談",
                    ],
                    0),
                new(
                    "Khi phát hiện rủi ro có thể trễ deadline, bạn nên làm gì theo đúng nguyên tắc Horenso?",
                    "Báo sớm ngay khi phát hiện vấn đề kèm phương án đề xuất để quản lý kịp xử lý.",
                    [
                        "Đợi đến đúng hạn rồi mới báo là chưa xong.",
                        "Tự im lặng làm lại một mình không nói ai biết.",
                        "Chủ động báo cáo tình hình ngay và xin ý kiến phương án xử lý.",
                        "Nhờ đồng nghiệp báo giùm vào tuần sau.",
                    ],
                    2),
                new(
                    "Trước khi bước tới bàn cấp trên để báo cáo tiến độ, câu mở lời lịch sự nhất là gì?",
                    "今よろしいでしょうか / 少々お時間よろしいでしょうか tôn trọng thời gian của đối phương.",
                    [
                        "今すぐ聞いてください。",
                        "すみません、今少々お時間よろしいでしょうか。",
                        "ちょっと待ってください。",
                        "元気ですか。",
                    ],
                    1),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            TopicTitle: "Speaking N3 · Giao tiếp công việc & phỏng vấn",
            TopicDescription: "Kỹ năng nói thực chiến khi xin việc và bắt đầu đi làm tại doanh nghiệp Nhật: phỏng vấn, Horenso, nghe điện thoại.",
            SortOrder: 209,
            EstimatedMinutes: 20,
            Title: "Nghe điện thoại và tiếp nhận lời nhắn công việc (電話対応)",
            LearningObjectives: "Dùng đúng câu chào điện thoại công sở, chuyển máy lịch sự và ghi nhận lời nhắn khi người phụ trách vắng mặt.",
            Description: """
                Mục tiêu giao tiếp: Xử lý cuộc gọi công việc chuyên nghiệp — không dùng もしもし khi nghe máy công ty mà dùng お電話ありがとうございます / お世話になっております.

                Hội thoại mẫu:
                受信: お電話ありがとうございます。リキパス株式会社のミンでございます。
                相手: いつもお世話になっております。田中と申します。佐藤様はいらっしゃいますか。
                受信: 申し訳ございません。佐藤はただいま席を外しております。よろしければご伝言をお預かりいたしましょうか。

                Mẹo luyện nói:
                - Khi nói về người trong công ty mình với khách bên ngoài, KHÔNG gắn 様/さん vào tên đồng nghiệp (nói 佐藤は…, không nói 佐藤様は…).
                """,
            Vocabularies:
            [
                new("席を外す", "せきをはずす", "Rời khỏi chỗ ngồi tạm thời", "山田はただいま席を外しております。", "Anh Yamada hiện đang rời khỏi chỗ ngồi ạ."),
                new("折り返し", "おりかえし", "Gọi lại / phản hồi lại ngay sau đó", "戻り次第、折り返しご連絡いたします。", "Ngay khi quay lại, chúng tôi sẽ liên hệ lại ạ."),
                new("伝言", "でんごん", "Lời nhắn", "ご伝言をお預かりいたしましょうか。", "Tôi có thể nhận giúp lời nhắn không ạ?"),
            ],
            Grammars:
            [
                new("お世話になっております", "いつもお世話になっております", "Câu chào chuẩn khi gọi/nghe điện thoại với khách hàng hoặc đối tác.", "いつもお世話になっております。リキパスのミンと申します。", "Cảm ơn anh/chị luôn hỗ trợ. Tôi là Minh từ công ty RikiPath."),
                new("V 次第、～いたします", "Động từ thể ます (bỏ ます) + 次第", "Ngay sau khi việc A xảy ra thì lập tức làm việc B.", "担当者が戻り次第、折り返しお電話いたします。", "Ngay khi người phụ trách quay lại, chúng tôi sẽ gọi lại ngay ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi khách hàng bên ngoài gọi hỏi gặp trưởng phòng Sato của công ty bạn (hiện đang ra ngoài), câu nào đúng chuẩn Nhật?",
                    "Với khách bên ngoài, bỏ kính ngữ さん/様 cho người công ty mình (nội bộ = ウチ).",
                    [
                        "佐藤様は今トイレに行っています。",
                        "申し訳ございません。佐藤はただいま席を外しております。",
                        "もしもし、佐藤さんはいませんよ。",
                        "佐藤社長様はお休みです。",
                    ],
                    1),
                new(
                    "Trong công việc, khi nhấc máy điện thoại công ty, bạn KHÔNG nên mở đầu bằng từ nào?",
                    "もしもし chỉ dùng cho điện thoại cá nhân; điện thoại công sở dùng お電話ありがとうございます hoặc はい、〇〇株式会社でございます.",
                    [
                        "お電話ありがとうございます。",
                        "はい、〇〇株式会社でございます。",
                        "いつもお世話になっております。",
                        "もしもし。",
                    ],
                    3),
                new(
                    "Cụm 「戻り次第、折り返しご連絡いたします」 có nghĩa là gì?",
                    "戻り次第 = ngay khi quay lại; 折り返しご連絡いたします = sẽ liên hệ lại.",
                    [
                        "Ngay khi quay lại, chúng tôi sẽ liên hệ lại với anh/chị.",
                        "Xin hãy gọi lại vào ngày mai.",
                        "Hôm nay công ty chúng tôi nghỉ làm.",
                        "Tôi sẽ gửi bưu điện vào tuần sau.",
                    ],
                    0),
            ]),

        // =========================================================================
        // SPEAKING — N2 (Đi làm chuyên nghiệp & Công sở Nhật Bản)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N2",
            TopicTitle: "Speaking N2 · Tiếng Nhật công sở & họp hành",
            TopicDescription: "Nói tiếng Nhật chuyên nghiệp tại môi trường doanh nghiệp: kính ngữ chuẩn, phát biểu trong cuộc họp và xử lý sự cố với khách hàng.",
            SortOrder: 210,
            EstimatedMinutes: 25,
            Title: "Kính ngữ thực chiến với cấp trên và khách hàng (敬語・ビジネスマナー)",
            LearningObjectives: "Phân biệt và sử dụng chính xác Tôn kính ngữ (尊敬語) cho hành động của khách và Khiêm nhường ngữ (謙譲語) cho hành động của bản thân.",
            Description: """
                Mục tiêu giao tiếp: Giao tiếp với khách hàng và ban lãnh đạo bằng kính ngữ chuẩn, tránh lỗi nhầm lẫn giữa hành động của mình và đối phương.

                Hội thoại mẫu:
                営業: 本日はお忙しい中お越しいただき、ありがとうございます。資料をお持ちいたしましたので、どうぞご覧ください。
                顧客: ありがとうございます。後ほど拝見します。
                営業: ご不明な点がございましたら、いつでもお申し付けください。

                Mẹo luyện nói:
                - Đối phương xem: ご覧になる (尊敬語) · Mình xem: 拝見する (謙譲語).
                - Đối phương nói: おっしゃる · Mình nói: 申す / 申し上げる.
                """,
            Vocabularies:
            [
                new("拝見する", "はいけんする", "Xem (khiêm nhường ngữ của 見る)", "お送りいただいた資料を拝見いたしました。", "Tôi đã xem tài liệu mà anh/chị gửi ạ."),
                new("おっしゃる", "おっしゃる", "Nói (tôn kính ngữ của 言う)", "部長のおっしゃるとおりだと思います。", "Tôi nghĩ đúng như những gì trưởng phòng đã nói ạ."),
                new("承知する", "しょうちする", "Đã rõ, xin tiếp nhận (khiêm nhường, lịch sự hơn 了解)", "かしこまりました。承知いたしました。", "Vâng, tôi đã hiểu rõ và xin tiếp nhận ạ."),
            ],
            Grammars:
            [
                new("お + V(ます) + いたします", "お + Động từ bỏ ます + いたします", "Mẫu khiêm nhường ngữ lịch sự cho hành động mình làm vì đối phương.", "詳しい日程は後ほどメールでお送りいたします。", "Lịch trình chi tiết tôi xin phép gửi qua email sau ạ."),
                new("お + V(ます) + ください / いただけますか", "お + Động từ bỏ ます + ください", "Mẫu tôn kính ngữ mời hoặc nhờ khách hàng thực hiện hành động.", "こちらでお掛けになって少々お待ちください。", "Xin mời quý khách ngồi tại đây và chờ trong giây lát ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi bạn đã xem tài liệu khách hàng gửi và muốn báo lại với khách, câu nào dùng đúng Khiêm nhường ngữ?",
                    "Hành động của bản thân (xem tài liệu của khách) phải dùng 拝見いたしました, không dùng ご覧になりました.",
                    [
                        "資料をご覧になりました。",
                        "お送りいただいた資料を拝見いたしました。",
                        "資料をおっしゃいました。",
                        "資料をいらっしゃいました。",
                    ],
                    1),
                new(
                    "Khi cấp trên giao việc, cách đáp lại chuyên nghiệp và lịch sự hơn 「了解しました」 là gì?",
                    "Trong công sở Nhật, 承知いたしました hoặc かしこまりました được dùng với cấp trên/khách hàng (了解 chỉ nên dùng với đồng cấp/cấp dưới).",
                    [
                        "わかったよ。",
                        "承知いたしました。",
                        "いいよ。",
                        "拝見しました。",
                    ],
                    1),
                new(
                    "Câu 「お忙しい中お越しいただき、ありがとうございます」 thường dùng khi nào?",
                    "お越しいただく là cách nói tôn kính cho 来る (đến thăm).",
                    [
                        "Cảm ơn khách hàng/đối tác đã dành thời gian đến thăm công ty.",
                        "Xin lỗi vì mình đến trễ.",
                        "Chào tạm biệt đồng nghiệp cuối ngày.",
                        "Nhờ khách hàng gửi email lại.",
                    ],
                    0),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N2",
            TopicTitle: "Speaking N2 · Tiếng Nhật công sở & họp hành",
            TopicDescription: "Nói tiếng Nhật chuyên nghiệp tại môi trường doanh nghiệp: kính ngữ chuẩn, phát biểu trong cuộc họp và xử lý sự cố với khách hàng.",
            SortOrder: 211,
            EstimatedMinutes: 25,
            Title: "Trình bày ý kiến và phản biện trong cuộc họp (会議での発言)",
            LearningObjectives: "Biết dẫn nhập ý kiến, ghi nhận quan điểm đối phương trước khi phản biện mềm và chốt đề xuất cụ thể trong cuộc họp.",
            Description: """
                Mục tiêu giao tiếp: Tham gia họp nhóm/họp khách hàng tự tin — biết đồng tình một phần, nêu góc nhìn khác và đưa đề xuất mang tính xây dựng.

                Hội thoại mẫu:
                発言者: ただいまのご意見はごもっともだと存じます。一方で、開発コストと納期の観点から見ますと、まずは優先度の高い機能から導入させていただくのが現実的ではないでしょうか。

                Mẹo luyện nói:
                - Trước khi phản biện, luôn công nhận ý đối phương bằng ～ごもっともですが / おっしゃる通りですが.
                - Dùng ～ではないでしょうか để đề xuất nhẹ nhàng, dễ nhận được sự đồng thuận.
                """,
            Vocabularies:
            [
                new("観点", "かんてん", "Góc nhìn, quan điểm đánh giá", "品質の観点から再確認する必要があります。", "Cần kiểm tra lại dưới góc độ chất lượng."),
                new("提案する", "ていあんする", "Đề xuất, kiến nghị", "改善案を二つ提案させていただきます。", "Tôi xin phép đề xuất hai phương án cải thiện."),
                new("優先度", "ゆうせんど", "Mức độ ưu tiên", "優先度の高い課題から順に対応しましょう。", "Hãy xử lý lần lượt từ các vấn đề có độ ưu tiên cao."),
            ],
            Grammars:
            [
                new("N の観点から見ますと", "Danh từ + の観点から（見ると／見ますと）", "Đánh giá vấn đề dựa trên một tiêu chí hoặc góc nhìn cụ thể (chi phí, chất lượng, người dùng).", "使いやすさの観点から見ますと、A案のほうが優れています。", "Xét từ góc độ dễ sử dụng thì phương án A vượt trội hơn."),
                new("V ではないでしょうか", "Thể thường (N/Adj-na bỏ だ) + ではないでしょうか", "Đưa ra ý kiến hoặc đề xuất một cách lịch sự, khách quan trong cuộc họp.", "まずは小規模で試してみるのがよいのではないでしょうか。", "Thử triển khai ở quy mô nhỏ trước chẳng phải sẽ tốt hơn sao?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi muốn nêu ý kiến trái chiều trong cuộc họp tại công ty Nhật mà vẫn giữ không khí hợp tác, nên mở đầu thế nào?",
                    "Công nhận ý đối phương trước (おっしゃる通りですが / ごもっともですが) rồi mới nối bằng 一方で (mặt khác).",
                    [
                        "それは完全に間違っています。",
                        "おっしゃる通りだと存じます。一方で、別の観点からも検討したいのですが。",
                        "そんな案は無理です。",
                        "特に意見はありませんが反対です。",
                    ],
                    1),
                new(
                    "Mẫu câu 「～の観点から見ますと」 giúp phần trình bày đạt hiệu quả gì?",
                    "Làm rõ tiêu chí đánh giá (chi phí, thời gian, bảo mật, trải nghiệm) để lập luận thuyết phục hơn.",
                    [
                        "Cho thấy người nói đang xét vấn đề theo tiêu chí cụ thể và có lập luận.",
                        "Dùng để xin phép ra khỏi phòng họp.",
                        "Dùng để khen ngợi đồ ăn.",
                        "Chỉ dùng khi nói chuyện với trẻ em.",
                    ],
                    0),
                new(
                    "Câu 「A案を採用するのが現実的ではないでしょうか」 có sắc thái thế nào?",
                    "ではないでしょうか đưa ra đề xuất một cách lịch sự và mang tính gợi mở thảo luận.",
                    [
                        "Ép buộc mọi người phải chọn phương án A.",
                        "Đề xuất lịch sự rằng chọn phương án A có lẽ là thực tế nhất.",
                        "Bác bỏ hoàn toàn phương án A.",
                        "Hỏi xem ai là người viết phương án A.",
                    ],
                    1),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N2",
            TopicTitle: "Speaking N2 · Tiếng Nhật công sở & họp hành",
            TopicDescription: "Nói tiếng Nhật chuyên nghiệp tại môi trường doanh nghiệp: kính ngữ chuẩn, phát biểu trong cuộc họp và xử lý sự cố với khách hàng.",
            SortOrder: 212,
            EstimatedMinutes: 25,
            Title: "Xin lỗi, xử lý sự cố và đàm phán tiến độ (トラブル対応・交渉)",
            LearningObjectives: "Xin lỗi đúng chuẩn khi phát sinh lỗi, giải thích nguyên nhân ngắn gọn, cam kết thời điểm khắc phục và đàm phán điều chỉnh tiến độ.",
            Description: """
                Mục tiêu giao tiếp: Giữ bình tĩnh khi xảy ra sự cố công việc — trình bày đủ 4 bước: Xin lỗi chân thành → Tình trạng/Nguyên nhân → Thời điểm khắc phục → Biện pháp phòng tái diễn.

                Hội thoại mẫu:
                担当: この度は多大なご迷惑をおかけし、大変申し訳ございません。現在原因を特定しており、本日17時までに修正版をご提出いたします。再発防止のため、二重チェック体制を徹底いたします。

                Mẹo luyện nói:
                - Không đổ lỗi hoàn cảnh trước khi xin lỗi; luôn nói 申し訳ございません trước tiên.
                - Luôn chốt mốc thời gian cụ thể (本日17時までに…) để tạo sự an tâm cho khách hàng.
                """,
            Vocabularies:
            [
                new("原因", "げんいん", "Nguyên nhân", "現在、不具合の原因を調査しております。", "Hiện tại chúng tôi đang điều tra nguyên nhân lỗi."),
                new("再発防止", "さいはつぼうし", "Phòng chống tái diễn", "再発防止策をチーム全体で共有しました。", "Chúng tôi đã chia sẻ biện pháp phòng chống tái diễn cho cả nhóm."),
                new("納期", "のうき", "Hạn bàn giao (deadline)", "納期の調整についてご相談させていただけますでしょうか。", "Tôi có thể trao đổi về việc điều chỉnh hạn bàn giao được không ạ?"),
            ],
            Grammars:
            [
                new("ご迷惑をおかけし、大変申し訳ございません", "（多大な）ご迷惑をおかけし、大変申し訳ございません", "Câu xin lỗi trang trọng chuẩn công sở khi gây bất tiện hoặc sự cố cho khách hàng/đối tác.", "確認漏れによりご迷惑をおかけし、大変申し訳ございません。", "Tôi vô cùng xin lỗi vì đã gây phiền hà do sơ sót trong khâu kiểm tra."),
                new("～までに V いたします", "Mốc thời gian + までに + Khiêm nhường ngữ", "Cam kết rõ ràng thời hạn hoàn thành hành động khắc phục.", "明日正午までに改善報告書をご提出いたします。", "Tôi xin cam kết nộp báo cáo khắc phục trước 12 giờ trưa mai."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi phát sinh lỗi giao nhầm dữ liệu cho khách hàng, thứ tự trình bày chuyên nghiệp nhất là gì?",
                    "Chuẩn xử lý sự cố tại công ty Nhật: Xin lỗi → Giải thích nguyên nhân/tình hình → Thời hạn khắc phục → Biện pháp chống tái diễn.",
                    [
                        "Đổ lỗi cho đồng nghiệp → hứa khi nào rảnh sẽ sửa.",
                        "Xin lỗi chân thành → nêu rõ tình trạng/nguyên nhân → chốt thời hạn khắc phục → cam kết chống tái diễn.",
                        "Im lặng tự sửa rồi không báo khách.",
                        "Nói lỗi này nhỏ nên khách tự sửa cũng được.",
                    ],
                    1),
                new(
                    "Cụm 「再発防止策」 trong báo cáo sự cố mang nghĩa là gì?",
                    "再発 (tái phát) + 防止 (phòng chống) + 策 (biện pháp).",
                    [
                        "Biện pháp phòng chống sự cố tái diễn.",
                        "Kế hoạch tổ chức tiệc công ty.",
                        "Danh sách khách hàng mới.",
                        "Đề xuất tăng lương định kỳ.",
                    ],
                    0),
                new(
                    "Để thương lượng lùi hạn bàn giao một cách lịch sự, câu nào phù hợp nhất?",
                    "Dùng ご相談させていただけますでしょうか thể hiện sự tôn trọng và mong muốn thảo luận cùng giải pháp.",
                    [
                        "納期を来週にします。",
                        "間に合わないので待ってください。",
                        "恐れ入りますが、納期の調整についてご相談させていただけますでしょうか。",
                        "納期は忘れました。",
                    ],
                    2),
            ]),

        // =========================================================================
        // WRITING — N5 (Viết câu & đoạn ngắn cơ bản)
        // =========================================================================
        new(
            SkillCode: "WRITING",
            LevelCode: "N5",
            TopicTitle: "Writing N5 · Viết câu và đoạn ngắn cơ bản",
            TopicDescription: "Luyện viết câu đúng trợ từ, đoạn giới thiệu bản thân, nhật ký sinh hoạt và tin nhắn ngắn bằng tiếng Nhật.",
            SortOrder: 213,
            EstimatedMinutes: 15,
            Title: "Viết đoạn giới thiệu bản thân và gia đình (自己紹介文)",
            LearningObjectives: "Viết đoạn văn 4–6 câu giới thiệu bản thân, gia đình, sở thích với thể です・ます thống nhất và đúng dấu câu tiếng Nhật (、và 。).",
            Description: """
                Mục tiêu kỹ năng viết: Viết trọn vẹn đoạn giới thiệu bản thân rõ ý, dùng đúng trợ từ は・の・で và không trộn lẫn thể thường với thể lịch sự.

                Bài viết mẫu:
                はじめまして。わたしはランです。ベトナム人です。家族は四人です。父と母と弟がいます。趣味は音楽を聞くことです。今、毎日日本語を勉強しています。どうぞよろしくお願いします。

                Lưu ý trình bày:
                - Dùng dấu phẩy 「、」 và dấu chấm 「。」 của tiếng Nhật.
                - Thống nhất dùng đuôi です / ます trong toàn bộ đoạn văn.
                """,
            Vocabularies:
            [
                new("趣味", "しゅみ", "Sở thích", "わたしの趣味は料理を作ることです。", "Sở thích của tôi là nấu ăn."),
                new("家族", "かぞく", "Gia đình", "家族は五人です。", "Gia đình tôi có 5 người."),
                new("毎日", "まいにち", "Mỗi ngày", "毎日一時間ぐらい日本語を勉強しています。", "Mỗi ngày tôi học tiếng Nhật khoảng một tiếng."),
            ],
            Grammars:
            [
                new("趣味は V(る) ことです", "趣味は + Động từ thể từ điển + ことです", "Diễn đạt sở thích bằng cách danh từ hóa động từ với こと.", "わたしの趣味は写真を撮ることです。", "Sở thích của tôi là chụp ảnh."),
                new("N は [Số lượng] です", "Danh từ + は + Số đếm + です", "Nêu số lượng thành viên trong gia đình hoặc số lượng đồ vật.", "わたしの家族は四人です。", "Gia đình tôi có bốn người."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Câu nào diễn đạt đúng ngữ pháp 'Sở thích của tôi là đọc sách'?",
                    "Trước ことです phải dùng động từ thể từ điển (読む), không dùng ます.",
                    [
                        "わたしの趣味は本を読むことです。",
                        "わたしの趣味は本を読みますことです。",
                        "わたしの趣味は本を読んでことです。",
                        "わたしの趣味は本を読むのです。",
                    ],
                    0),
                new(
                    "Khi viết đoạn văn ngắn ở trình độ N5, lỗi cần tránh nhất về văn phong là gì?",
                    "Trong một đoạn văn cần thống nhất thể lịch sự (です・ます) hoặc thể thường (だ・である), không trộn lẫn tùy tiện.",
                    [
                        "Dùng dấu chấm 「。」 ở cuối câu.",
                        "Trộn lẫn câu kết thúc bằng です・ます với câu kết thúc bằng だ・る trong cùng một đoạn.",
                        "Viết từ 4 đến 6 câu ngắn rõ ý.",
                        "Dùng trợ từ は để nêu chủ đề câu.",
                    ],
                    1),
                new(
                    "Để viết 'Tôi sống ở Hà Nội cùng với gia đình', trợ từ nào điền vào chỗ trống: 「家族（　）ハノイ（　）住んでいます」?",
                    "と = cùng với; に = nơi cư trú đi với động từ 住んでいます.",
                    [
                        "を / で",
                        "と / に",
                        "が / へ",
                        "の / から",
                    ],
                    1),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N5",
            TopicTitle: "Writing N5 · Viết câu và đoạn ngắn cơ bản",
            TopicDescription: "Luyện viết câu đúng trợ từ, đoạn giới thiệu bản thân, nhật ký sinh hoạt và tin nhắn ngắn bằng tiếng Nhật.",
            SortOrder: 214,
            EstimatedMinutes: 15,
            Title: "Viết nhật ký sinh hoạt hằng ngày (一日の日記)",
            LearningObjectives: "Sắp xếp các hoạt động theo trình tự thời gian, dùng đúng trợ từ に (giờ) / で (nơi hành động) và từ nối それから.",
            Description: """
                Mục tiêu kỹ năng viết: Viết đoạn nhật ký 5–6 câu kể lại một ngày học tập/làm việc mạch lạc theo dòng thời gian.

                Bài viết mẫu:
                きょうは六時半に起きました。朝ごはんを食べてから、バスで会社へ行きました。会社で午後五時まで働きました。それから、スーパーで野菜を買いました。夜は家で日本語を復習しました。とても充実した一日でした。

                Lưu ý viết:
                - Sau mốc giờ cụ thể luôn dùng trợ từ に (六時半に).
                - Nơi diễn ra hành động dùng で (会社で働きました).
                """,
            Vocabularies:
            [
                new("日記", "にっき", "Nhật ký", "毎日短い日本語の日記を書いています。", "Mỗi ngày tôi đều viết một đoạn nhật ký tiếng Nhật ngắn."),
                new("復習する", "ふくしゅうする", "Ôn tập lại bài cũ", "寝る前に今日の単語を復習しました。", "Trước khi ngủ tôi đã ôn lại từ vựng hôm nay."),
                new("それから", "それから", "Sau đó, tiếp theo", "晩ごはんを食べました。それから、シャワーを浴びました。", "Tôi đã ăn tối. Sau đó tôi đi tắm."),
            ],
            Grammars:
            [
                new("V1 てから、V2", "Động từ 1 thể て + から、Động từ 2", "Nối hai hành động xảy ra theo thứ tự trước – sau rõ ràng.", "宿題をしてから、ゲームをします。", "Sau khi làm bài tập xong, tôi sẽ chơi game."),
                new("[Thời gian] に / [Địa điểm] で V", "Mốc giờ + に / Địa điểm hành động + で + Động từ", "Phân biệt rõ trợ từ chỉ thời điểm (に) và địa điểm thực hiện hành động (で).", "七時に図書館で本を読みました。", "Lúc 7 giờ tôi đã đọc sách ở thư viện."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Điền trợ từ đúng cho câu: 「毎朝七時（　）起きて、学校（　）勉強します。」",
                    "Thời điểm cụ thể (七時) dùng に; địa điểm diễn ra hành động học (学校) dùng で.",
                    [
                        "で / に",
                        "に / で",
                        "を / へ",
                        "が / を",
                    ],
                    1),
                new(
                    "Câu 「朝ごはんを食べてから、出かけました」 có nghĩa là gì?",
                    "V1 てから V2 = Sau khi làm V1 thì làm V2.",
                    [
                        "Trước khi ăn sáng tôi đã ra ngoài.",
                        "Sau khi ăn sáng xong tôi đã ra ngoài.",
                        "Tôi vừa ăn sáng vừa đi bộ.",
                        "Vì không ăn sáng nên tôi ở nhà.",
                    ],
                    1),
                new(
                    "Khi kể một chuỗi hoạt động trong ngày, từ nối nào giúp đoạn nhật ký tự nhiên nhất?",
                    "それから / そのあと (Sau đó) dùng để nối các câu hành động kế tiếp nhau.",
                    [
                        "それから",
                        "いくら",
                        "だれ",
                        "はじめまして",
                    ],
                    0),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N5",
            TopicTitle: "Writing N5 · Viết câu và đoạn ngắn cơ bản",
            TopicDescription: "Luyện viết câu đúng trợ từ, đoạn giới thiệu bản thân, nhật ký sinh hoạt và tin nhắn ngắn bằng tiếng Nhật.",
            SortOrder: 215,
            EstimatedMinutes: 15,
            Title: "Viết tin nhắn ngắn rủ bạn và hẹn lịch (短いメッセージ)",
            LearningObjectives: "Viết tin nhắn ngắn đầy đủ 4 thông tin (Ai – Làm gì – Khi nào – Ở đâu) rõ ràng, lịch sự.",
            Description: """
                Mục tiêu kỹ năng viết: Viết tin nhắn qua LINE/chat bằng tiếng Nhật để mời bạn đi ăn, đi học nhóm hoặc xác nhận chỗ gặp.

                Bài viết mẫu:
                田中さん、こんにちは。ミンです。
                今週の日曜日、ひまですか。よかったら、いっしょにベトナム料理を食べに行きませんか。
                お昼の十二時に駅の前で会いましょう。返事を待っています。

                Lưu ý viết:
                - Luôn ghi tên người nhận ở đầu (〇〇さん) và ghi đủ thời gian + địa điểm gặp để đối phương dễ trả lời.
                """,
            Vocabularies:
            [
                new("返事", "へんじ", "Hồi âm, câu trả lời", "お返事を待っています。", "Tôi chờ hồi âm của bạn nhé."),
                new("待ち合わせ", "まちあわせ", "Hẹn gặp tại một điểm", "待ち合わせの場所は駅の東口です。", "Chỗ hẹn gặp là cửa Đông của nhà ga."),
                new("よかったら", "よかったら", "Nếu bạn thấy tiện / nếu được", "よかったら、いっしょに行きませんか。", "Nếu tiện thì bạn đi cùng mình nhé?"),
            ],
            Grammars:
            [
                new("V ましょう", "Động từ thể ます (bỏ ます) + ましょう", "Đề xuất cùng thực hiện một hành động (hãy cùng...).", "十時に駅の前で会いましょう。", "Chúng ta hãy gặp nhau trước nhà ga lúc 10 giờ nhé."),
                new("よかったら、V ませんか", "よかったら + Động từ ませんか", "Lời mời rất tự nhiên và lịch sự trong tin nhắn.", "よかったら、土曜日にカフェで勉強しませんか。", "Nếu được thì thứ Bảy cùng học ở quán cà phê nhé?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Một tin nhắn rủ bạn đi ăn đầy đủ thông tin nên có những yếu tố nào?",
                    "Cần có lời chào/tên người nhận, lời mời, thời gian và địa điểm gặp.",
                    [
                        "Chỉ cần nhắn một chữ 「ごはん」.",
                        "Lời chào, lời mời, thời gian, địa điểm và câu chờ phản hồi.",
                        "Chỉ viết ngày tháng năm sinh của mình.",
                        "Không cần ghi giờ hay địa điểm.",
                    ],
                    1),
                new(
                    "Trong tin nhắn, câu 「返事を待っています」 mang ý nghĩa gì?",
                    "返事 = hồi âm; 待っています = đang chờ.",
                    [
                        "Tôi đang chờ hồi âm của bạn.",
                        "Tôi đã quên mất tin nhắn.",
                        "Bạn không cần trả lời đâu.",
                        "Tôi đang đợi xe buýt.",
                    ],
                    0),
                new(
                    "Chọn câu đề xuất chỗ gặp đúng ngữ pháp:",
                    "Địa điểm gặp gỡ đi với trợ từ で + 会いましょう.",
                    [
                        "図書館を会いましょう。",
                        "図書館で会いましょう。",
                        "図書館が会いましょう。",
                        "図書館は会いましょう。",
                    ],
                    1),
            ]),

        // =========================================================================
        // WRITING — N4 (Viết đoạn văn đời sống & thư ngắn)
        // =========================================================================
        new(
            SkillCode: "WRITING",
            LevelCode: "N4",
            TopicTitle: "Writing N4 · Viết đoạn văn đời sống & thư từ",
            TopicDescription: "Viết đoạn văn mạch lạc kể trải nghiệm, viết tin nhắn xin nghỉ/đổi lịch và viết về kế hoạch học tập.",
            SortOrder: 216,
            EstimatedMinutes: 18,
            Title: "Viết đoạn kể về kỷ niệm hoặc chuyến đi (思い出・旅行記)",
            LearningObjectives: "Triển khai đoạn văn 6–8 câu theo bố cục Mở bài – Diễn biến – Cảm nhận, kết hợp tốt liên từ しかし / それで.",
            Description: """
                Mục tiêu kỹ năng viết: Kể lại một chuyến đi hoặc kỷ niệm đáng nhớ có đầu có cuối, biết miêu tả cảm xúc bằng tính từ và mệnh đề lý do.

                Bài viết mẫu:
                先月、友だちとダナンへ旅行に行きました。初日は雨が降っていたので、少し残念でした。しかし、二日目はとてもいい天気になり、海で泳いだり、おいしいシーフードを食べたりしました。景色がとてもきれいで、いい思い出になりました。また機会があったら行きたいです。

                Lưu ý viết:
                - Bố cục 3 phần: (1) Đi đâu, khi nào, với ai → (2) Chuyện gì xảy ra / đã làm gì → (3) Cảm nhận & mong muốn sau chuyến đi.
                """,
            Vocabularies:
            [
                new("思い出", "おもいで", "Kỷ niệm", "日本の旅行は一生の思い出になりました。", "Chuyến du lịch Nhật Bản đã trở thành kỷ niệm cả đời."),
                new("景色", "けしき", "Phong cảnh", "山の上からの景色がすばらしかったです。", "Phong cảnh nhìn từ đỉnh núi thật tuyệt vời."),
                new("機会", "きかい", "Cơ hội, dịp", "また機会があったら、ぜひ行きたいです。", "Nếu có dịp nữa tôi nhất định muốn đi."),
            ],
            Grammars:
            [
                new("A が、B / しかし、B", "Câu A + が、Câu B (hoặc Câu A。しかし、Câu B)", "Tạo sự tương phản làm đoạn kể sinh động hơn (trời mưa nhưng hôm sau nắng đẹp...).", "道は少し混んでいましたが、無事に着きました。", "Đường hơi đông một chút nhưng chúng tôi đã đến nơi an toàn."),
                new("～たら、V たいです", "Động từ thể た + ら、～たいです", "Diễn đạt mong muốn trong tương lai nếu có điều kiện/cơ hội.", "時間があったら、京都のお寺をゆっくり見たいです。", "Nếu có thời gian, tôi muốn thong thả ngắm các ngôi chùa ở Kyoto."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Liên từ 「しかし」 dùng trong đoạn văn khi nào?",
                    "しかし (Tuy nhiên / Nhưng mà) dùng ở đầu câu sau để nêu ý tương phản với câu trước.",
                    [
                        "Khi muốn bổ sung ý tương phản với câu phía trước.",
                        "Khi muốn liệt kê danh sách mua sắm.",
                        "Khi muốn chào tạm biệt người đọc.",
                        "Khi muốn hỏi giờ.",
                    ],
                    0),
                new(
                    "Câu kết 「とてもいい思い出になりました」 dùng để làm gì trong bài viết kể chuyện?",
                    "Tóm gọn cảm nhận chung và khép lại đoạn văn một cách tự nhiên.",
                    [
                        "Mở đầu bài viết bằng thời gian.",
                        "Kết bài bằng cảm nhận tích cực về trải nghiệm vừa kể.",
                        "Đặt câu hỏi cho người đọc.",
                        "Giải thích quy tắc ngữ pháp.",
                    ],
                    1),
                new(
                    "Cách chia thể ～たら nào đúng với động từ ある (có)?",
                    "ある → thể た là あった → あったら (nếu có).",
                    [
                        "あるたら",
                        "ありたら",
                        "あったら",
                        "あたら",
                    ],
                    2),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N4",
            TopicTitle: "Writing N4 · Viết đoạn văn đời sống & thư từ",
            TopicDescription: "Viết đoạn văn mạch lạc kể trải nghiệm, viết tin nhắn xin nghỉ/đổi lịch và viết về kế hoạch học tập.",
            SortOrder: 217,
            EstimatedMinutes: 18,
            Title: "Viết tin nhắn xin nghỉ học / xin đổi hẹn lịch sự (欠席・変更連絡)",
            LearningObjectives: "Viết tin nhắn báo vắng hoặc đổi lịch gửi giáo viên/quản lý với đầy đủ lời xin lỗi, lý do và hành động bù đắp.",
            Description: """
                Mục tiêu kỹ năng viết: Viết thông báo xin nghỉ học, xin đến muộn hoặc xin đổi giờ hẹn rõ ràng, lịch sự và có trách nhiệm.

                Bài viết mẫu:
                山田先生、お世話になっております。クラスのミンです。
                申し訳ありませんが、今朝から熱があるため、本日の授業を欠席させていただきます。
                授業の資料は後ほど確認し、宿題も期限までに提出いたします。よろしくお願いいたします。

                Lưu ý viết:
                - Ghi rõ tên mình/lớp ở đầu tin nhắn để giáo viên nhận ra ngay.
                - Nêu ngắn gọn lý do (熱があるため / 急用のため) và thể hiện tinh thần tự chủ (sẽ xem lại tài liệu / nộp bài đầy đủ).
                """,
            Vocabularies:
            [
                new("欠席", "けっせき", "Vắng mặt, nghỉ học/nghỉ họp", "体調不良のため、本日の授業を欠席します。", "Vì sức khỏe không tốt nên tôi xin nghỉ buổi học hôm nay."),
                new("体調不良", "たいちょうふりょう", "Tình trạng sức khỏe không tốt", "体調不良で病院へ行きます。", "Vì không khỏe trong người nên tôi đi bệnh viện."),
                new("提出する", "ていしゅつする", "Nộp (bài tập, báo cáo, tài liệu)", "宿題は明日までに提出いたします。", "Tôi sẽ nộp bài tập trước ngày mai ạ."),
            ],
            Grammars:
            [
                new("N のため / V(る) ため", "Danh từ + のため / Thể thường + ため", "Nêu nguyên nhân/lý do trang trọng hơn から trong tin nhắn và văn bản.", "急用のため、少し遅れてしまいます。", "Vì có việc gấp nên tôi sẽ đến muộn một chút."),
                new("V させていただきます", "Động từ thể sai khiến (て) + いただきます", "Xin phép thực hiện việc gì đó một cách lịch sự, khiêm nhường (như xin nghỉ).", "本日は早退させていただきます。", "Hôm nay tôi xin phép về sớm ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi viết tin nhắn xin nghỉ học gửi giáo viên, cụm từ nào diễn đạt lý do sức khỏe lịch sự và phổ biến nhất?",
                    "体調不良のため là cách viết lịch sự, chuẩn mực cho lý do sức khỏe.",
                    [
                        "遊びたいから",
                        "体調不良のため",
                        "眠いですから",
                        "行きたくないから",
                    ],
                    1),
                new(
                    "Trong mẫu tin nhắn xin nghỉ, vì sao nên thêm câu 「宿題は期限までに提出いたします」?",
                    "Thể hiện thái độ có trách nhiệm với việc học/công việc dù phải xin nghỉ.",
                    [
                        "Cho thấy người viết có trách nhiệm và chủ động theo kịp bài.",
                        "Để xin giáo viên không cần làm bài tập nữa.",
                        "Để kéo dài tin nhắn không cần thiết.",
                        "Vì bắt buộc theo luật ngữ pháp N4.",
                    ],
                    0),
                new(
                    "Cách nối danh từ 「急用」(việc gấp) với 「ため」 nào đúng?",
                    "Danh từ + の + ため: 急用のため.",
                    [
                        "急用なため",
                        "急用だため",
                        "急用のため",
                        "急用をため",
                    ],
                    2),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N4",
            TopicTitle: "Writing N4 · Viết đoạn văn đời sống & thư từ",
            TopicDescription: "Viết đoạn văn mạch lạc kể trải nghiệm, viết tin nhắn xin nghỉ/đổi lịch và viết về kế hoạch học tập.",
            SortOrder: 218,
            EstimatedMinutes: 18,
            Title: "Viết đoạn nêu thói quen học tập và mục tiêu (学習目標)",
            LearningObjectives: "Dùng thành thạo ～ようにしています (duy trì thói quen), ～ために (mục đích) và ～つもりです (dự định).",
            Description: """
                Mục tiêu kỹ năng viết: Viết đoạn văn 6–8 câu trình bày mục tiêu học tiếng Nhật, khó khăn hiện tại và thói quen rèn luyện mỗi ngày.

                Bài viết mẫu:
                わたしの目標は今年中にJLPT N3に合格することです。今は聞き取りがまだ苦手なので、毎日三十分ぐらい日本語のニュースを聞くようにしています。また、覚えた表現を使うために、週に二回短い日記を書いています。これからもあきらめずに続けるつもりです。

                Lưu ý viết:
                - Kết hợp Mục tiêu (目標は～) + Khó khăn (～が苦手なので) + Thói quen cụ thể (～ようにしています) + Quyết tâm (～つもりです).
                """,
            Vocabularies:
            [
                new("目標", "もくひょう", "Mục tiêu", "次の試験で合格することが目標です。", "Mục tiêu của tôi là đỗ kỳ thi tiếp theo."),
                new("習慣", "しゅうかん", "Thói quen", "毎朝単語を十個覚える習慣をつけました。", "Tôi đã tạo thói quen học 10 từ vựng mỗi sáng."),
                new("苦手", "にがて", "Yếu, kém (về kỹ năng nào đó)", "漢字を書くのが少し苦手です。", "Tôi hơi yếu phần viết chữ Hán."),
            ],
            Grammars:
            [
                new("V(る/ない) ようにしています", "Động từ thể từ điển / thể ない + ようにしています", "Diễn đạt nỗ lực duy trì một thói quen tốt hằng ngày.", "毎日少しでも日本語を話すようにしています。", "Tôi đang cố gắng nói tiếng Nhật mỗi ngày dù chỉ một chút."),
                new("V(る) ために / N のために", "Động từ thể từ điển + ために / Danh từ + のために", "Chỉ mục đích hướng tới khi làm một hành động.", "日本で働くために、敬語を勉強しています。", "Để làm việc tại Nhật, tôi đang học kính ngữ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Mẫu câu nào diễn đạt chính xác 'Tôi đang cố gắng duy trì thói quen viết nhật ký mỗi tối'?",
                    "V(る) ようにしています dùng để nói về thói quen chủ động duy trì.",
                    [
                        "毎晩日記を書くようにしています。",
                        "毎晩日記を書いたつもりです。",
                        "毎晩日記を書かなければなりませんでした。",
                        "毎晩日記を書いてあげます。",
                    ],
                    0),
                new(
                    "Điền dạng đúng vào chỗ trống: 「JLPTに（　）ために、毎日問題を解いています。」",
                    "Trước ために dùng động từ thể từ điển (合格する).",
                    [
                        "合格して",
                        "合格します",
                        "合格する",
                        "合格した",
                    ],
                    2),
                new(
                    "Từ 「苦手 (にがて)」 mang nghĩa nào trong câu 「会話が苦手です」?",
                    "苦手 = yếu, không giỏi, thấy khó ở một lĩnh vực.",
                    [
                        "Rất giỏi hội thoại.",
                        "Không giỏi / còn yếu về hội thoại.",
                        "Thích hội thoại nhất.",
                        "Chưa từng học hội thoại.",
                    ],
                    1),
            ]),

        // =========================================================================
        // WRITING — N3 (Viết văn bản thực dụng & công việc cơ bản)
        // =========================================================================
        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            TopicTitle: "Writing N3 · Viết báo cáo & văn bản thực dụng",
            TopicDescription: "Viết bài nghị luận ngắn so sánh quan điểm, báo cáo công việc ngày/tuần (日報・週報) và đoạn tự giới thiệu năng lực (自己PR).",
            SortOrder: 219,
            EstimatedMinutes: 20,
            Title: "Viết bài nêu quan điểm so sánh hai lựa chọn (意見文・比較)",
            LearningObjectives: "Viết bài nghị luận ngắn 8–10 câu nêu ưu/nhược điểm hai mặt (Ví dụ: làm việc từ xa vs tại văn phòng) và chốt lập trường thuyết phục.",
            Description: """
                Mục tiêu kỹ năng viết: Lập luận cân bằng, tránh một chiều — biết phân tích ưu điểm của cả hai phương án trước khi đưa kết luận cá nhân.

                Bài viết mẫu:
                近年、在宅勤務と出社勤務のどちらがよいか議論されています。在宅勤務には通勤時間を省けるという利点があります。一方で、同僚とのコミュニケーションが減りやすいという課題もあります。したがって、業務内容に応じて両方を柔軟に組み合わせるべきだと考えます。

                Cấu trúc gợi ý:
                1. Đặt vấn đề (近年、～議論されています)
                2. Mặt A (～という利点があります)
                3. Mặt B tương phản (一方で、～という課題もあります)
                4. Kết luận (したがって、～べきだと考えます).
                """,
            Vocabularies:
            [
                new("利点", "りてん", "Ưu điểm, lợi thế", "オンライン学習には場所を選ばない利点があります。", "Học trực tuyến có ưu điểm là không bị giới hạn địa điểm."),
                new("課題", "かだい", "Vấn đề tồn đọng, thách thức", "集中力を保つことが大きな課題です。", "Duy trì sự tập trung là một thách thức lớn."),
                new("柔軟に", "じゅうなんに", "Một cách linh hoạt", "状況に応じて柔軟に対応することが大切です。", "Ứng xử linh hoạt tùy theo tình huống là điều rất quan trọng."),
            ],
            Grammars:
            [
                new("一方で、～", "Câu 1。一方で、Câu 2", "Mặt khác — đối chiếu hai khía cạnh (ưu điểm và nhược điểm, phương án A và B).", "便利な一方で、セキュリティ面での注意が必要です。", "Một mặt thì tiện lợi, mặt khác cần chú ý về bảo mật."),
                new("N に応じて", "Danh từ + に応じて", "Tùy theo (tình huống, nhu cầu, năng lực).", "目的に応じて勉強方法を変えるべきです。", "Nên thay đổi phương pháp học tùy theo mục đích."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Từ nối nào thường dùng ở câu kết luận sau khi đã phân tích hai mặt của vấn đề?",
                    "したがって / そのため (Do đó / Vì vậy) dùng để dẫn tới câu kết luận logic.",
                    [
                        "したがって",
                        "たとえば",
                        "ところが",
                        "もしもし",
                    ],
                    0),
                new(
                    "Cụm 「一方で」 trong bài văn so sánh hai lựa chọn có vai trò gì?",
                    "Chuyển sang phân tích mặt đối lập hoặc khía cạnh còn lại một cách khách quan.",
                    [
                        "Giới thiệu khía cạnh đối lập / mặt còn lại của vấn đề.",
                        "Lặp lại đúng câu phía trước.",
                        "Kết thúc email công việc.",
                        "Dùng để liệt kê ngày tháng.",
                    ],
                    0),
                new(
                    "Câu 「業務内容に応じて働き方を選ぶ」 có nghĩa là gì?",
                    "に応じて = tùy theo, tương ứng với.",
                    [
                        "Chọn cách làm việc tùy theo nội dung công việc.",
                        "Không quan tâm đến nội dung công việc.",
                        "Bắt buộc mọi người làm việc giống hệt nhau.",
                        "Chỉ làm việc vào buổi sáng.",
                    ],
                    0),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            TopicTitle: "Writing N3 · Viết báo cáo & văn bản thực dụng",
            TopicDescription: "Viết bài nghị luận ngắn so sánh quan điểm, báo cáo công việc ngày/tuần (日報・週報) và đoạn tự giới thiệu năng lực (自己PR).",
            SortOrder: 220,
            EstimatedMinutes: 20,
            Title: "Viết báo cáo công việc cuối ngày / cuối tuần (日報・週報)",
            LearningObjectives: "Trình bày báo cáo tiến độ (日報/週報) súc tích bằng gạch đầu dòng: Việc đã làm, Tiến độ %, Vướng mắc và Kế hoạch ngày mai.",
            Description: """
                Mục tiêu kỹ năng viết: Viết báo cáo công việc hằng ngày (日報) rõ ràng, dùng danh từ hóa/đầu mục để cấp trên đọc lướt trong 30 giây là nắm được ngay.

                Bài viết mẫu:
                【本日の業務報告】2026/12/16 ミン
                1. 本日の実施内容
                ・ログイン画面のUI修正（完了・100%）
                ・API連携テスト（進行中・70%）
                2. 課題・相談事項
                ・テスト環境の一部データ取得に時間がかかっています。明日午前中に原因を確認します。
                3. 明日の予定
                ・API連携テストの完了および結果報告

                Mẹo viết:
                - Tách rõ 3 mục: 実施内容 (Đã làm) ・ 課題 (Vấn đề) ・ 明日の予定 (Kế hoạch ngày mai).
                """,
            Vocabularies:
            [
                new("日報", "にっぽう", "Báo cáo công việc hằng ngày", "退勤前に日報を提出します。", "Tôi nộp báo cáo cuối ngày trước khi tan làm."),
                new("進行中", "しんこうちゅう", "Đang tiến hành (in progress)", "設計書の作成は現在進行中です。", "Việc soạn tài liệu thiết kế hiện đang tiến hành."),
                new("実施内容", "じっしないよう", "Nội dung đã thực hiện", "本日の実施内容を箇条書きでまとめました。", "Tôi đã tóm tắt nội dung thực hiện hôm nay bằng gạch đầu dòng."),
            ],
            Grammars:
            [
                new("N の実施・完了（体言止め）", "Danh từ hóa / kết thúc bằng danh từ trong gạch đầu dòng", "Văn phong gọn gàng chuẩn báo cáo Nhật: dùng danh từ thay cho câu dài lặp lại ～しました.", "・顧客向け資料の作成（完了）", "・Soạn tài liệu gửi khách hàng (Hoàn tất)."),
                new("～ております", "Động từ thể て + おります", "Thể khiêm nhường của ～ています, dùng rất nhiều trong báo cáo công việc.", "現在、不具合の原因を調査しております。", "Hiện tại tôi đang điều tra nguyên nhân lỗi ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Báo cáo công việc cuối ngày (日報) chuẩn trong công ty Nhật thường gồm 3 phần cốt lõi nào?",
                    "Gồm: Nội dung đã thực hiện hôm nay, Vấn đề/cần trao đổi, và Kế hoạch ngày mai.",
                    [
                        "Việc đã thực hiện · Vấn đề/vướng mắc · Kế hoạch ngày mai.",
                        "Thực đơn bữa trưa · Thời tiết · Sở thích cá nhân.",
                        "Chỉ ghi một câu 'Hôm nay tôi rất mệt'.",
                        "Lịch sử thành lập công ty.",
                    ],
                    0),
                new(
                    "Trạng thái 「進行中 (しんこうちゅう)」 cạnh một đầu việc nghĩa là gì?",
                    "進行中 = đang tiến hành, chưa hoàn tất 100%.",
                    [
                        "Đã hủy bỏ.",
                        "Đang thực hiện (chưa xong hoàn toàn).",
                        "Chưa bắt đầu.",
                        "Đã hoàn thành từ tháng trước.",
                    ],
                    1),
                new(
                    "Vì sao báo cáo công việc thường dùng cách gạch đầu dòng kết thúc bằng danh từ (体言止め) như 「テスト結果の共有」?",
                    "Giúp báo cáo ngắn gọn, mạch lạc và quản lý đọc nắm ý chính rất nhanh.",
                    [
                        "Giúp súc tích, dễ đọc lướt và đúng chuẩn văn bản công sở Nhật.",
                        "Vì không biết chia động từ.",
                        "Chỉ để dùng cho văn thơ.",
                        "Để người đọc không hiểu nội dung.",
                    ],
                    0),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            TopicTitle: "Writing N3 · Viết báo cáo & văn bản thực dụng",
            TopicDescription: "Viết bài nghị luận ngắn so sánh quan điểm, báo cáo công việc ngày/tuần (日報・週報) và đoạn tự giới thiệu năng lực (自己PR).",
            SortOrder: 221,
            EstimatedMinutes: 20,
            Title: "Viết thư xin việc và giới thiệu năng lực (履歴書・自己PR)",
            LearningObjectives: "Viết đoạn 自己PR thuyết phục bằng cách gắn điểm mạnh với 1 thành tích/ví dụ thực tế và giá trị mang lại cho doanh nghiệp.",
            Description: """
                Mục tiêu kỹ năng viết: Viết đoạn 自己PR (Tự giới thiệu năng lực) dài 150–250 chữ tiếng Nhật dùng trong CV (履歴書) hoặc đơn ứng tuyển.

                Bài viết mẫu:
                わたしの強みは「課題を整理し、周囲と協力して解決する力」です。大学の卒業制作ではリーダーを務め、メンバー間の認識のずれを週次ミーティングと進捗表で解消しました。その結果、予定どおりに開発を完了できました。この経験を貴社のチーム開発でも生かし、品質向上に貢献したいと考えております。

                Lưu ý viết:
                - Trong văn viết (CV, email), gọi công ty ứng tuyển là **貴社 (きしゃ)** (không dùng 御社).
                - Luôn có dẫn chứng cụ thể (Kết quả đạt được) thay vì chỉ tự khen chung chung.
                """,
            Vocabularies:
            [
                new("強み", "つよみ", "Thế mạnh, điểm nổi trội", "わたしの強みは粘り強く継続する力です。", "Thế mạnh của tôi là sự bền bỉ kiên trì."),
                new("貴社", "きしゃ", "Quý công ty (dùng trong văn viết: CV, Email)", "貴社の事業内容に強く惹かれました。", "Tôi rất ấn tượng với lĩnh vực kinh doanh của quý công ty."),
                new("取り組む", "とりくむ", "Nỗ lực bắt tay vào thực hiện", "新しい技術の習得に積極的に取り組みました。", "Tôi đã tích cực nỗ lực tiếp thu công nghệ mới."),
            ],
            Grammars:
            [
                new("その結果、～ことができました", "その結果 + Kết quả cụ thể", "Nêu thành quả rõ ràng chứng minh cho hành động bạn vừa kể trong 自己PR.", "毎日進捗を共有しました。その結果、納期より二日早く完了できました。", "Tôi đã chia sẻ tiến độ mỗi ngày. Kết quả là hoàn thành sớm hơn hạn hai ngày."),
                new("～を務め、～", "Vai trò + を務め（て）", "Đảm nhiệm một vai trò (trưởng nhóm, người phụ trách) trong dự án.", "プロジェクトのリーダーを務め、進行管理を担当しました。", "Tôi đã đảm nhiệm vai trò trưởng dự án và phụ trách quản lý tiến độ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi viết CV (履歴書) hoặc thư xin việc gửi nhà tuyển dụng Nhật, từ nào dùng để gọi công ty đối phương?",
                    "Văn viết dùng 貴社 (きしゃ); văn nói (phỏng vấn) dùng 御社 (おんしゃ).",
                    [
                        "貴社 (きしゃ)",
                        "御社 (おんしゃ)",
                        "弊社 (へいしゃ)",
                        "当社 (とうしゃ)",
                    ],
                    0),
                new(
                    "Yếu tố nào khiến đoạn 自己PR thuyết phục nhà tuyển dụng hơn hẳn?",
                    "Đưa ra một ví dụ thực tế (hành động cụ thể + kết quả đạt được) chứng minh cho thế mạnh.",
                    [
                        "Chỉ liệt kê 10 tính từ khen bản thân mà không có dẫn chứng.",
                        "Gắn 1 thế mạnh cốt lõi với ví dụ thực tế, kết quả đạt được và cách áp dụng vào công ty.",
                        "Viết thật dài về các môn học hồi tiểu học.",
                        "Dùng thật nhiều từ lóng thân mật.",
                    ],
                    1),
                new(
                    "Câu 「リーダーを務めました」 có nghĩa là gì?",
                    "務める (つとめる) = đảm nhiệm vai trò, chức vụ.",
                    [
                        "Tôi đã rời khỏi nhóm.",
                        "Tôi đã đảm nhiệm vai trò trưởng nhóm.",
                        "Tôi đang tìm trưởng nhóm.",
                        "Tôi không thích làm việc nhóm.",
                    ],
                    1),
            ]),

        // =========================================================================
        // WRITING — N2 (Viết Email & Văn bản công sở chuyên nghiệp)
        // =========================================================================
        new(
            SkillCode: "WRITING",
            LevelCode: "N2",
            TopicTitle: "Writing N2 · Email & văn bản công sở Nhật Bản",
            TopicDescription: "Thành thạo viết Business Email, email nhờ hỗ trợ, điều phối lịch họp và email xin lỗi/báo cáo khắc phục sự cố tại công ty Nhật.",
            SortOrder: 222,
            EstimatedMinutes: 25,
            Title: "Viết Email công việc chuẩn Nhật: cấu trúc 6 phần (ビジネスメール基本)",
            LearningObjectives: "Nắm trọn cấu trúc 6 phần chuẩn của Business Email Nhật Bản: Tiêu đề (件名), Người nhận (宛名), Chào mở đầu, Xưng danh, Nội dung chính, Kết thư & Chữ ký.",
            Description: """
                Mục tiêu kỹ năng viết: Viết Email công việc đúng quy chuẩn doanh nghiệp Nhật — rõ tiêu đề, đúng kính ngữ nội/ngoại bộ và dễ đọc.

                Email mẫu:
                件名：【ご共有】12月度定例会議の議事録について

                株式会社〇〇
                営業部 佐藤様

                いつも大変お世話になっております。リキパス株式会社のミンです。
                先ほどの定例会議の議事録をお送りいたしますので、ご確認のほどよろしくお願いいたします。
                ご不明な点や修正箇所がございましたら、遠慮なくお知らせください。

                引き続きよろしくお願いいたします。

                Lưu ý:
                - Nội bộ công ty dùng 「お疲れ様です」; gửi khách hàng/đối tác dùng 「いつも大変お世話になっております」.
                """,
            Vocabularies:
            [
                new("件名", "けんめい", "Tiêu đề email (Subject)", "件名は一目で内容が分かるように書きましょう。", "Hãy viết tiêu đề email sao cho nhìn thoáng qua là hiểu ngay nội dung."),
                new("議事録", "ぎじろく", "Biên bản cuộc họp", "本日の会議の議事録を添付いたします。", "Tôi xin đính kèm biên bản cuộc họp hôm nay."),
                new("引き続き", "ひきつづき", "Tiếp tục (dùng ở câu kết email)", "引き続きどうぞよろしくお願いいたします。", "Rất mong tiếp tục nhận được sự hợp tác của anh/chị."),
            ],
            Grammars:
            [
                new("ご確認のほどよろしくお願いいたします", "ご + Danh từ động từ (確認・検討・対応) + のほどよろしくお願いいたします", "Câu kết trang trọng đề nghị đối phương xác nhận, xem xét hoặc xử lý.", "ご多忙の折恐縮ですが、ご確認のほどよろしくお願いいたします。", "Xin lỗi làm phiền lúc anh/chị bận rộn, rất mong anh/chị xem xác nhận giúp ạ."),
                new("～がございましたら、お知らせください", "ご不明な点 / 修正箇所 + がございましたら + お知らせください", "Mở ngỏ phản hồi một cách chuyên nghiệp ở cuối email.", "ご不明な点がございましたら、いつでもお知らせください。", "Nếu có điểm nào chưa rõ, xin anh/chị đừng ngần ngại báo lại ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi gửi email cho KHÁCH HÀNG bên ngoài công ty, lời chào mở đầu nào đúng chuẩn?",
                    "Với khách hàng/đối tác bên ngoài luôn dùng いつもお世話になっております (không dùng お疲れ様です — câu đó chỉ dùng nội bộ).",
                    [
                        "お疲れ様です。",
                        "いつも大変お世話になっております。",
                        "元気ですか。",
                        "おはよう。",
                    ],
                    1),
                new(
                    "Tiêu đề (件名) nào đạt chuẩn Business Email Nhật Bản nhất?",
                    "Tiêu đề chuẩn ngắn gọn, có phân loại 【...】 và nêu rõ chủ đề cụ thể.",
                    [
                        "こんにちは",
                        "お願いします",
                        "【ご確認依頼】12月度定例会議の議事録について",
                        "メールを送ります",
                    ],
                    2),
                new(
                    "Cụm 「ご確認のほどよろしくお願いいたします」 dùng khi nào?",
                    "Dùng khi muốn nhờ đối phương xem và xác nhận tài liệu/thông tin một cách trang trọng.",
                    [
                        "Nhờ đối phương kiểm tra/xác nhận nội dung vừa gửi một cách lịch sự.",
                        "Hủy hợp đồng với khách hàng.",
                        "Xin nghỉ phép năm.",
                        "Cảm ơn vì món quà sinh nhật.",
                    ],
                    0),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N2",
            TopicTitle: "Writing N2 · Email & văn bản công sở Nhật Bản",
            TopicDescription: "Thành thạo viết Business Email, email nhờ hỗ trợ, điều phối lịch họp và email xin lỗi/báo cáo khắc phục sự cố tại công ty Nhật.",
            SortOrder: 223,
            EstimatedMinutes: 25,
            Title: "Viết Email nhờ hỗ trợ, đính kèm tài liệu và hẹn lịch họp (依頼・日程調整メール)",
            LearningObjectives: "Sử dụng thuần thục lời đệm (クッション言葉) như お忙しいところ恐れ入りますが, nêu rõ hạn phản hồi và đề xuất 2–3 khung giờ họp.",
            Description: """
                Mục tiêu kỹ năng viết: Viết Email nhờ xem xét tài liệu hoặc hẹn lịch họp khiến đối phương dễ xử lý ngay — luôn có lời đệm lịch sự, danh sách khung giờ gợi ý và hạn trả lời rõ ràng.

                Email mẫu:
                件名：【日程調整のお願い】次回お打ち合わせについて

                〇〇様
                いつもお世話になっております。リキパスのミンです。
                お忙しいところ恐れ入りますが、次回のお打ち合わせの日程を調整させていただきたく存じます。
                下記候補日より、ご都合のよろしい日時をお知らせいただけますでしょうか。
                ・12月18日（金）10:00〜11:00
                ・12月21日（月）14:00〜15:00
                なお、関連資料を添付いたしましたので、事前にご確認いただけますと幸いです。
                お手数をおかけいたしますが、12月17日（木）までにご返信いただけますでしょうか。
                よろしくお願いいたします。
                """,
            Vocabularies:
            [
                new("日程調整", "にっていちょうせい", "Sắp xếp, điều phối lịch trình", "お打ち合わせの日程調整をお願いいたします。", "Xin nhờ anh/chị điều phối lịch cho buổi trao đổi ạ."),
                new("添付", "てんぷ", "Đính kèm (tệp tin trong email)", "見積書をPDFにて添付いたしました。", "Tôi đã đính kèm bảng báo giá dưới dạng PDF ạ."),
                new("候補日", "こうほび", "Ngày đề xuất / ngày ứng viên", "候補日を三つ挙げさせていただきました。", "Tôi xin phép đưa ra ba ngày đề xuất ạ."),
            ],
            Grammars:
            [
                new("お忙しいところ恐れ入りますが、～", "お忙しいところ恐れ入りますが + Nội dung nhờ vả", "Câu đệm kinh điển (クッション言葉) làm mềm lời nhờ vả trong Business Email.", "お忙しいところ恐れ入りますが、ご確認いただけますでしょうか。", "Xin lỗi làm phiền lúc anh/chị bận rộn, anh/chị có thể xác nhận giúp được không ạ?"),
                new("V ていただけますと幸いです", "Động từ thể て + いただけますと幸いです", "Rất mong/sẽ rất lấy làm vinh hạnh nếu anh/chị giúp cho (rất lịch sự trong email nhờ vả).", "今週中にご返信いただけますと幸いです。", "Tôi sẽ rất cảm kích nếu nhận được phản hồi của anh/chị trong tuần này ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi viết email hẹn lịch họp (日程調整) gửi khách hàng, cách viết nào chuyên nghiệp và tiết kiệm thời gian cho khách nhất?",
                    "Chủ động đề xuất sẵn 2–3 khung giờ cụ thể (có thứ trong tuần) để khách chỉ việc chọn.",
                    [
                        "Chỉ hỏi 'Khi nào anh rảnh?' mà không gợi ý khung giờ.",
                        "Đưa sẵn 2–3 khung giờ đề xuất rõ ngày/thứ/giờ và nhờ khách chọn.",
                        "Ấn định 1 giờ duy nhất bắt khách phải tham gia.",
                        "Không ghi nội dung cuộc họp là gì.",
                    ],
                    1),
                new(
                    "Cụm 「お忙しいところ恐れ入りますが」 trong email được gọi là gì và có tác dụng gì?",
                    "Là クッション言葉 (câu đệm lịch sự), giúp giảm cảm giác đột ngột khi nhờ vả hoặc yêu cầu.",
                    [
                        "Câu đệm lịch sự giúp lời nhờ vả trở nên mềm mỏng, tôn trọng đối phương.",
                        "Câu dùng để từ chối mua hàng.",
                        "Chữ ký cuối email.",
                        "Tiêu đề bắt buộc cho mọi file đính kèm.",
                    ],
                    0),
                new(
                    "Câu 「添付ファイルをご確認いただけますと幸いです」 có nghĩa là gì?",
                    "添付ファイル = tệp đính kèm; ご確認いただけますと幸いです = rất mong anh/chị xem xác nhận giúp.",
                    [
                        "Tôi quên chưa đính kèm tệp rồi.",
                        "Rất mong anh/chị xem và xác nhận giúp tệp đính kèm ạ.",
                        "Xin hãy xóa tệp đính kèm đi.",
                        "Tôi sẽ gửi tệp vào tháng sau.",
                    ],
                    1),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N2",
            TopicTitle: "Writing N2 · Email & văn bản công sở Nhật Bản",
            TopicDescription: "Thành thạo viết Business Email, email nhờ hỗ trợ, điều phối lịch họp và email xin lỗi/báo cáo khắc phục sự cố tại công ty Nhật.",
            SortOrder: 224,
            EstimatedMinutes: 25,
            Title: "Viết Email xin lỗi khách hàng và báo cáo khắc phục sự cố (お詫び・報告書)",
            LearningObjectives: "Viết Email xin lỗi (お詫びメール) đúng mực, trung thực về nguyên nhân, nêu rõ phương án khắc phục và biện pháp chống tái diễn.",
            Description: """
                Mục tiêu kỹ năng viết: Viết Email xin lỗi và báo cáo khắc phục chuyên nghiệp khi gửi nhầm tài liệu, sai số liệu hoặc chậm tiến độ.

                Email mẫu:
                件名：【お詫びとご報告】請求書データ誤送信の件

                株式会社〇〇 佐藤様
                いつも大変お世話になっております。リキパス株式会社のミンです。
                先ほどお送りいたしました請求書に誤りがございましたこと、深くお詫び申し上げます。
                確認いたしましたところ、入力時のチェック漏れが原因でございました。
                正しい請求書を本メールに添付いたしましたので、差し替えのほどお願い申し上げます。
                今後は複数名での確認を徹底し、再発防止に努めてまいります。
                この度は多大なご迷惑をおかけし、誠に申し訳ございませんでした。
                """,
            Vocabularies:
            [
                new("お詫び", "おわび", "Lời xin lỗi (trang trọng)", "この度は不手際があり、深くお詫び申し上げます。", "Tôi xin chân thành gửi lời xin lỗi vì sự sơ suất lần này."),
                new("差し替え", "さしかえ", "Thay thế (bản cũ bằng bản mới đúng)", "修正版を送付いたしますので、差し替えをお願いいたします。", "Tôi xin gửi bản đã sửa, nhờ anh/chị thay thế giúp bản cũ ạ."),
                new("徹底する", "てっていする", "Thực hiện triệt để, nghiêm ngặt", "今後は二重チェックを徹底してまいります。", "Từ nay trở đi chúng tôi sẽ thực hiện kiểm tra chéo một cách triệt để."),
            ],
            Grammars:
            [
                new("深くお詫び申し上げます", "～こと、深くお詫び申し上げます", "Lời xin lỗi ở mức độ trang trọng nhất trong văn bản kinh doanh Nhật Bản.", "納期が遅れましたこと、深くお詫び申し上げます。", "Chúng tôi xin chân thành gửi lời xin lỗi sâu sắc vì việc bàn giao chậm trễ."),
                new("～に努めてまいります", "再発防止 / 品質向上 + に努めてまいります", "Cam kết tiếp tục nỗ lực từ nay về sau (dùng kết hợp khiêm nhường ngữ まいる).", "再発防止と信頼回復に努めてまいります。", "Chúng tôi sẽ nỗ lực phòng chống tái diễn và khôi phục niềm tin."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi phát hiện vừa gửi nhầm tệp báo giá sai số liệu cho khách hàng, tiêu đề email xin lỗi nào rõ ràng nhất?",
                    "Ghi rõ 【お詫び】 kèm nội dung sự việc để khách nhận diện ngay và mở đọc sớm.",
                    [
                        "ごめんなさい",
                        "【お詫びと訂正】お見積書の内容誤りについて",
                        "新しいファイルです",
                        "確認してください",
                    ],
                    1),
                new(
                    "Câu 「深くお詫び申し上げます」 thể hiện mức độ nào trong Business Email?",
                    "Là mẫu xin lỗi cực kỳ trang trọng, dùng với khách hàng/đối tác khi có sai sót nghiêm trọng.",
                    [
                        "Lời xin lỗi thân mật giữa bạn bè.",
                        "Lời xin lỗi trang trọng nhất trong văn bản doanh nghiệp Nhật.",
                        "Lời cảm ơn sau khi ký hợp đồng.",
                        "Lời chúc mừng năm mới.",
                    ],
                    1),
                new(
                    "Trong email xin lỗi vì gửi nhầm tài liệu, hành động nào nên kèm theo ngay trong email đó?",
                    "Gửi kèm luôn bản đã chỉnh sửa đúng (差し替え) + nêu ngắn nguyên nhân + cam kết chống tái diễn.",
                    [
                        "Đính kèm ngay bản đúng để thay thế, nêu nguyên nhân và biện pháp phòng tái diễn.",
                        "Chỉ xin lỗi mà không gửi lại bản đúng.",
                        "Đổ lỗi cho máy tính bị hỏng và kết thúc email.",
                        "Chờ khách hàng hỏi rồi mới gửi bản đúng.",
                    ],
                    0),
            ]),

        // =========================================================================
        // REGISTER & KEIGO — Phân biệt 3 sắc thái: Bạn bè ↔ Lịch sự ↔ Kính ngữ
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N4",
            TopicTitle: "Speaking · Phân biệt Bạn bè, Lịch sự & Kính ngữ",
            TopicDescription: "Luyện chọn đúng cách nói theo từng đối tượng: bạn bè thân mật (タメ口), lịch sự thông thường (丁寧語) và kính ngữ với người lớn tuổi/cấp trên (敬語).",
            SortOrder: 225,
            EstimatedMinutes: 20,
            Title: "Nói chuyện với bạn bè (タメ口) khác gì nói lịch sự (丁寧語)?",
            LearningObjectives: "Phân biệt rõ thể thân mật (普通体/タメ口) với thể lịch sự (です・ます) và biết chuyển đổi tự nhiên theo mối quan hệ.",
            Description: """
                Mục tiêu giao tiếp: Nói chuyện tự nhiên, gần gũi với bạn bè nhưng lập tức chuyển sang thể lịch sự đúng mực khi nói với người mới quen, nhân viên cửa hàng hoặc đồng nghiệp chưa thân.

                Đối chiếu trực tiếp cùng tình huống:
                1) Rủ đi ăn trưa:
                   ・Bạn thân (タメ口): 「ねえ、今日ひま？一緒にランチ行かない？」
                   ・Lịch sự (丁寧語): 「すみません、今日お時間ありますか。よかったら一緒にお昼を食べませんか。」
                2) Cảm ơn & Đáp lại:
                   ・Bạn thân: 「ありがとう！助かったよ！」 → 「ううん、いいよ！」
                   ・Lịch sự: 「ありがとうございます。とても助かりました。」 → 「いえ、どういたしまして。」
                3) Nhờ giúp đỡ:
                   ・Bạn thân: 「ちょっとこれ手伝ってくれる？」
                   ・Lịch sự: 「すみませんが、こちらを手伝っていただけますか。」

                Lưu ý:
                - Tuyệt đối không dùng タメ口 với người lớn tuổi, người mới gặp lần đầu hoặc cấp trên.
                - Ngược lại, nói chuyện quá cứng nhắc với bạn thân bằng kính ngữ sẽ tạo cảm giác xa cách.
                """,
            Vocabularies:
            [
                new("タメ口", "ためぐち", "Cách nói thân mật, suồng sã như bạn bè ngang tuổi", "親しい友だちとはタメ口で話します。", "Với bạn thân thì tôi nói chuyện bằng giọng thân mật."),
                new("丁寧語", "ていねいご", "Thể lịch sự (đuôi です・ます)", "初めて会う人には丁寧語で話すのが基本です。", "Nói bằng thể lịch sự với người gặp lần đầu là nguyên tắc cơ bản."),
                new("親しい", "したしい", "Thân thiết, gần gũi", "彼は大学時代からの親しい友人です。", "Anh ấy là người bạn thân từ thời đại học."),
            ],
            Grammars:
            [
                new("普通体（タメ口） vs です・ます（丁寧語）", "Động từ/Tính từ thể thường (る・た・ない) vs thể lịch sự (ます・です)", "Dùng thể thường với bạn thân/người nhỏ tuổi trong gia đình; dùng です・ます với người lạ, đồng nghiệp, người lớn hơn.", "（ bạn thân ）明日行く？ ／ （ lịch sự ）明日行きますか。", "(Bạn thân) Mai đi không? / (Lịch sự) Ngày mai anh/chị có đi không ạ?"),
                new("V てくれる？ vs V ていただけますか", "Thể て + くれる？（bạn bè） vs Thể て + いただけますか（lịch sự）", "Chuyển đổi sắc thái khi nhờ vả tùy theo mức độ thân thiết với người nghe.", "（ bạn thân ）写真撮ってくれる？ ／ （ lịch sự ）写真を撮っていただけますか。", "(Bạn thân) Chụp giúp tớ tấm ảnh nhé? / (Lịch sự) Anh/chị có thể chụp giúp tôi một tấm ảnh được không ạ?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi lần đầu gặp một người Nhật lớn tuổi hơn tại buổi giao lưu, câu hỏi nào dùng đúng sắc thái?",
                    "Với người mới gặp và lớn tuổi hơn, bắt buộc dùng thể lịch sự (です・ます), tránh タメ口.",
                    [
                        "ねえ、どこに住んでるの？",
                        "はじめまして。どちらにお住まいですか。",
                        "あんた、何歳？",
                        "うん、よろしくね！",
                    ],
                    1),
                new(
                    "Khi nói chuyện với bạn thân bằng tuổi và muốn hỏi 'Cậu đã ăn cơm chưa?', câu nào tự nhiên nhất?",
                    "Với bạn thân, dùng thể thường ngắn gọn 「もうごはん食べた？」 tự nhiên hơn là dùng kính ngữ.",
                    [
                        "もうごはん食べた？",
                        "すでにお食事を召し上がられましたでしょうか。",
                        "食事を拝見いたしましたか。",
                        "お食事をおっしゃいましたか。",
                    ],
                    0),
                new(
                    "Chuyển câu thân mật 「ちょっと待って！」 sang câu lịch sự nói với khách hoặc người mới quen:",
                    "「少々お待ちいただけますか」 hoặc 「少しお待ちください」 là dạng lịch sự tương ứng.",
                    [
                        "ちょっと待て！",
                        "待たないで！",
                        "少々お待ちいただけますか。",
                        "待ったよ。",
                    ],
                    2),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            TopicTitle: "Speaking · Phân biệt Bạn bè, Lịch sự & Kính ngữ",
            TopicDescription: "Luyện chọn đúng cách nói theo từng đối tượng: bạn bè thân mật (タメ口), lịch sự thông thường (丁寧語) và kính ngữ với người lớn tuổi/cấp trên (敬語).",
            SortOrder: 226,
            EstimatedMinutes: 22,
            Title: "Chuyển đổi 3 cấp độ: Bạn bè ↔ Lịch sự ↔ Kính ngữ với người lớn tuổi & cấp trên (敬語)",
            LearningObjectives: "Thành thạo bảng chuyển đổi 3 cấp độ cho các động từ giao tiếp thiết yếu (đi, đến, ở, ăn, nói, xem, biết) khi nói với người lớn tuổi và cấp trên.",
            Description: """
                Mục tiêu giao tiếp: Phân biệt rạch ròi 3 tầng ngôn ngữ khi nói cùng một hành động với Bạn bè – Người ngang hàng – Người lớn tuổi / Cấp trên.

                Bảng đối chiếu 3 cấp độ sống còn:
                1) Ăn / Uống:
                   ・Bạn bè: 食べる・飲む（「これ食べる？」）
                   ・Lịch sự: 食べます・飲みます（「こちらを食べますか。」）
                   ・Kính ngữ (cho sếp/người lớn): 召し上がる（「どうぞ召し上がってください。」）
                   ・Khiêm nhường (cho bản thân): いただく（「ありがたくいただきます。」）
                2) Đi / Đến / Ở:
                   ・Bạn bè: 行く・来る・いる（「明日いる？」）
                   ・Lịch sự: 行きます・来ます・います（「明日いらっしゃいますか／いますか。」）
                   ・Kính ngữ (cho sếp/người lớn): いらっしゃる（「先生はいらっしゃいますか。」）
                   ・Khiêm nhường (cho bản thân): 参る・伺う・おる（「明日そちらへ伺います。」）
                3) Nói / Xem / Biết:
                   ・Nói: 言う → おっしゃる（sếp nói） / 申す（mình nói）
                   ・Xem: 見る → ご覧になる（sếp xem） / 拝見する（mình xem）
                   ・Biết: 知る → ご存知だ（sếp biết） / 存じる（mình biết）
                """,
            Vocabularies:
            [
                new("目上の人", "めうえのひと", "Người bề trên (người lớn tuổi, thầy cô, cấp trên)", "目上の人に対しては敬語を使うのがマナーです。", "Dùng kính ngữ với người bề trên là phép lịch sự cơ bản."),
                new("召し上がる", "めしあがる", "Ăn / uống (tôn kính ngữ của 食べる・飲む)", "温かいお茶をどうぞ召し上がってください。", "Xin mời bác/anh/chị dùng trà nóng ạ."),
                new("伺う", "うかがう", "Đi thăm / hỏi (khiêm nhường ngữ của 行く・聞く)", "明日十時に御社へ伺います。", "Ngày mai 10 giờ tôi xin phép đến quý công ty ạ."),
            ],
            Grammars:
            [
                new("尊敬語（いらっしゃる・おっしゃる・召し上がる・ご覧になる）", "Dùng để nâng hành động của NGƯỜI LỚN TUỔI / CẤP TRÊN / KHÁCH", "Tuyệt đối KHÔNG dùng 尊敬語 cho hành động của chính mình.", "社長は明日、大阪へいらっしゃいます。", "Giám đốc ngày mai sẽ đi Osaka ạ."),
                new("謙譲語（参る・伺う・申す・拝見する・いただく）", "Dùng để hạ hành động của BẢN THÂN nhằm tôn trọng đối phương", "Dùng khi nói về việc mình đến thăm, xem tài liệu, hỏi ý kiến hoặc nhận đồ từ cấp trên/người lớn tuổi.", "いただいた資料は先ほど拝見いたしました。", "Tài liệu anh/chị gửi tôi đã xem lúc nãy rồi ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi mời người lớn tuổi hoặc cấp trên dùng trà/bánh, câu nào dùng đúng Tôn kính ngữ (尊敬語)?",
                    "召し上がる là tôn kính ngữ của 食べる・飲む (dùng cho đối phương); いただく chỉ dùng cho bản thân.",
                    [
                        "どうぞ召し上がってください。",
                        "どうぞいただいてください。",
                        "早く食べてよ。",
                        "どうぞ拝見してください。",
                    ],
                    0),
                new(
                    "Khi bạn nói với thầy giáo rằng 'Ngày mai em sẽ đến phòng thầy', động từ nào đúng Khiêm nhường ngữ?",
                    "Hành động của bản thân đi tới nơi của người bề trên dùng 伺います (うかがいます).",
                    [
                        "明日、先生の研究室へいらっしゃいます。",
                        "明日、先生の研究室へ伺います。",
                        "明日、先生の研究室へおっしゃいます。",
                        "明日、先生の研究室へご覧になります。",
                    ],
                    1),
                new(
                    "Câu nào sau đây bị DÙNG SAI kính ngữ (lấy Tôn kính ngữ áp cho chính mình)?",
                    "わたしは拝見しました mới đúng; ご覧になりました là Tôn kính ngữ nên không được dùng cho chủ ngữ わたし.",
                    [
                        "社長はすでにお帰りになりました。",
                        "先生のおっしゃる通りです。",
                        "わたしはその資料をご覧になりました。",
                        "後ほどこちらからご連絡いたします。",
                    ],
                    2),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N4",
            TopicTitle: "Writing · Phân biệt Văn phong Bạn bè, Lịch sự & Kính ngữ",
            TopicDescription: "Luyện chọn đúng văn phong khi viết tin nhắn và thư/email cho bạn bè thân mật, đồng nghiệp và cấp trên/người lớn tuổi.",
            SortOrder: 227,
            EstimatedMinutes: 18,
            Title: "Viết tin nhắn cho bạn bè vs tin nhắn lịch sự cho thầy cô / đồng nghiệp",
            LearningObjectives: "Nhận diện và viết đúng 2 văn phong tin nhắn: thoải mái tự nhiên với bạn thân và gọn gàng lịch sự với thầy cô, đồng nghiệp.",
            Description: """
                Mục tiêu kỹ năng viết: Biết điều chỉnh cách xưng hô, đuôi câu và lời cảm ơn khi nhắn tin trên LINE/Slack cho đúng đối tượng.

                Đối chiếu 2 tin nhắn cùng mục đích (nhờ gửi ghi chú buổi học):
                ・Gửi bạn thân (タメ口):
                  「やっほー！今日の授業、ちょっと遅れちゃってメモ取れなかったんだ。よかったらノート見せてくれる？ありがとう！」
                ・Gửi thầy cô / đồng nghiệp chưa thân (丁寧語):
                  「佐藤さん、お疲れ様です。ミンです。本日の勉強会に少し遅れてしまい、前半のメモが取れませんでした。もしよろしければ、ノートを共有していただけますでしょうか。よろしくお願いいたします。」

                Lưu ý viết:
                - Với thầy cô/đồng nghiệp: luôn mở đầu bằng tên người nhận + lời chào (お疲れ様です / お世話になっております) + xưng tên mình.
                - Với bạn thân: có thể dùng ～ちゃった / ～んだ / ～てくれる？ để câu văn tự nhiên, gần gũi.
                """,
            Vocabularies:
            [
                new("敬称", "けいしょう", "Kính xưng gắn sau tên (さん・様・先生)", "目上の人には適切な敬称をつけて呼びます。", "Ta gắn kính xưng phù hợp khi gọi người bề trên."),
                new("相手", "あいて", "Đối phương, người nghe/người đọc", "相手との関係に合わせて言葉遣いを変えます。", "Thay đổi cách dùng từ tùy theo mối quan hệ với đối phương."),
                new("言葉遣い", "ことばづかい", "Cách dùng từ, cách ăn nói", "丁寧な言葉遣いを心がけています。", "Tôi luôn chú ý giữ cách dùng từ lịch sự."),
            ],
            Grammars:
            [
                new("V ちゃった（thân mật） vs V てしまいました（lịch sự）", "Thể rút gọn ちゃう・ちゃった dùng với bạn thân; てしまいました dùng trong tin nhắn lịch sự", "Cùng diễn tả sự tiếc nuối/lỡ làm gì, nhưng sắc thái trang trọng khác hẳn nhau.", "（ bạn thân ）忘れちゃった！ ／ （ lịch sự ）忘れてしまいました。", "(Bạn thân) Tớ lỡ quên mất rồi! / (Lịch sự) Tôi đã lỡ quên mất ạ."),
                new("もしよろしければ、V ていただけますでしょうか", "もしよろしければ + Thể て + いただけますでしょうか", "Mẫu nhờ vả rất lịch sự, mềm mỏng trong tin nhắn gửi thầy cô hoặc đồng nghiệp.", "もしよろしければ、写真をお送りいただけますでしょうか。", "Nếu anh/chị thấy tiện, anh/chị có thể gửi giúp tôi bức ảnh được không ạ?"),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Khi nhắn tin cho giáo viên để báo 'Em lỡ quên mang sách rồi ạ', cách viết nào phù hợp?",
                    "Không dùng thể rút gọn 忘れちゃった với giáo viên; dùng 忘れてしまいました kèm lời xin lỗi.",
                    [
                        "先生、本を忘れちゃった！ごめんね！",
                        "先生、申し訳ありません。教科書を忘れてしまいました。",
                        "教科書がないよ。",
                        "本、忘れた。",
                    ],
                    1),
                new(
                    "Khi nhắn tin cho bạn thân bằng tuổi để cảm ơn vì đã chỉ bài, câu nào tự nhiên nhất?",
                    "Với bạn thân dùng 教えてくれてありがとう！助かったよ！ gần gũi và đúng sắc thái.",
                    [
                        "ご教授いただき誠にありがとうございます。深く感謝申し上げます。",
                        "教えてくれてありがとう！すごく助かったよ！",
                        "お疲れ様です。ご確認のほどよろしくお願いいたします。",
                        "お忙しいところ恐れ入りますが、拝見いたしました。",
                    ],
                    1),
                new(
                    "Từ 「言葉遣い (ことばづかい)」 mang nghĩa là gì?",
                    "言葉遣い = cách dùng từ ngữ, cách diễn đạt phù hợp ngữ cảnh và đối tượng.",
                    [
                        "Cách dùng từ ngữ / lời ăn tiếng nói.",
                        "Tốc độ đánh máy bàn phím.",
                        "Số lượng chữ Hán trong bài.",
                        "Màu sắc của tin nhắn.",
                    ],
                    0),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            TopicTitle: "Writing · Phân biệt Văn phong Bạn bè, Lịch sự & Kính ngữ",
            TopicDescription: "Luyện chọn đúng văn phong khi viết tin nhắn và thư/email cho bạn bè thân mật, đồng nghiệp và cấp trên/người lớn tuổi.",
            SortOrder: 228,
            EstimatedMinutes: 22,
            Title: "Chuyển đổi văn phong viết: Bạn bè ↔ Lịch sự ↔ Email kính ngữ cho cấp trên",
            LearningObjectives: "Chuyển đổi mượt cùng một nội dung viết sang 3 cấp độ văn phong và tránh lỗi kính ngữ kép (二重敬語) thường gặp.",
            Description: """
                Mục tiêu kỹ năng viết: Viết cùng một thông điệp (báo đến trễ 10 phút / nhờ kiểm tra tài liệu) bằng 3 văn phong chuẩn xác mà không mắc lỗi sai kính ngữ.

                Ví dụ đối chiếu 3 cấp độ (Báo đến muộn 10 phút):
                1) Nhắn bạn thân:
                   「ごめん！電車が遅れてて、10分ぐらい遅れそう。先に食べてていいよ！」
                2) Nhắn đồng nghiệp ngang cấp:
                   「すみません、電車が遅れており、10分ほど遅刻しそうです。ご迷惑をおかけします。」
                3) Nhắn cấp trên / khách hàng (Kính ngữ):
                   「大変申し訳ございません。電車の遅延により、10分ほど到着が遅れる見込みでございます。お待たせしてしまい恐縮ですが、何卒よろしくお願い申し上げます。」

                Cảnh báo lỗi kính ngữ kép (二重敬語) cần tránh khi viết:
                - SAI: ご覧になられる → ĐÚNG: **ご覧になる**
                - SAI: おっしゃられる → ĐÚNG: **おっしゃる**
                - SAI: 拝見させていただく (dùng quá nhiều dễ rườm rà) → ĐÚNG gọn: **拝見いたします**
                """,
            Vocabularies:
            [
                new("文体", "ぶんたい", "Văn phong (thể thường / thể lịch sự / kính ngữ)", "メールの相手に合わせて文体を統一しましょう。", "Hãy thống nhất văn phong phù hợp với người nhận email."),
                new("恐縮ですが", "きょうしゅくですが", "Thật ngại quá / xin lỗi làm phiền (trang trọng)", "お忙しいところ恐縮ですが、ご確認をお願いいたします。", "Thật ngại quá khi anh/chị đang bận, xin nhờ anh/chị xác nhận giúp ạ."),
                new("二重敬語", "にじゅうけいご", "Kính ngữ kép (lỗi dùng chồng 2 lớp kính ngữ lên cùng 1 từ)", "「おっしゃられる」は二重敬語なので避けましょう。", "「おっしゃられる」 là lỗi kính ngữ kép nên hãy tránh dùng."),
            ],
            Grammars:
            [
                new("恐れ入りますが / 恐縮ですが", "恐れ入りますが + Yêu cầu/Thông báo lịch sự", "Câu đệm trang trọng dùng trong tin nhắn/email gửi người lớn tuổi, cấp trên và khách hàng.", "恐れ入りますが、明日までにご確認いただけますでしょうか。", "Xin lỗi làm phiền, anh/chị có thể xác nhận giúp trước ngày mai được không ạ?"),
                new("Tránh 二重敬語 (Kính ngữ kép)", "Dùng đúng 1 lớp kính ngữ chuẩn: おっしゃる・ご覧になる・いらっしゃる・伺う", "Không cộng thêm られる vào từ vốn đã là kính ngữ (tránh おっしゃられる, ご覧になられる).", "部長がおっしゃったとおりに修正いたしました。", "Tôi đã sửa đúng như trưởng phòng đã dặn ạ."),
            ],
            QuickCheckQuestions:
            [
                new(
                    "Câu nào sau đây KHÔNG bị lỗi kính ngữ kép (二重敬語)?",
                    "おっしゃる và ご覧になる vốn đã là tôn kính ngữ, không cộng thêm られる.",
                    [
                        "部長がおっしゃられた通りです。",
                        "資料をご覧になられましたか。",
                        "部長がおっしゃった通りに修正いたしました。",
                        "先生がお帰りになられました。",
                    ],
                    2),
                new(
                    "Khi nhắn tin cho cấp trên báo mình sẽ đến muộn 10 phút do tàu trễ, cách viết nào chuẩn mực nhất?",
                    "Dùng 大変申し訳ございません + 電車の遅延により + 遅れる見込みでございます.",
                    [
                        "ごめん！電車遅れてるから10分待って！",
                        "大変申し訳ございません。電車の遅延により、10分ほど到着が遅れる見込みでございます。",
                        "電車が遅れたので、仕方ないです。",
                        "10分遅れちゃったよ。",
                    ],
                    1),
                new(
                    "Cụm 「恐縮ですが (きょうしゅくですが)」 thường đặt ở đâu trong email gửi cấp trên/khách hàng?",
                    "Đặt ở đầu câu nhờ vả hoặc báo điều bất tiện để thể hiện sự khiêm nhường và tôn trọng.",
                    [
                        "Đặt ở đầu câu nhờ vả hoặc thông báo việc có thể gây phiền cho đối phương.",
                        "Dùng để khen bạn thân nấu ăn ngon.",
                        "Đặt ở dòng chữ ký số điện thoại.",
                        "Chỉ dùng khi viết nhật ký cá nhân.",
                    ],
                    0),
            ]),
    ];

    public static readonly SelfPracticeSetSeed[] SelfPracticeSets =
    [
        // =========================================================================
        // SELF-PRACTICE — WRITING BY LEVEL (N5 -> N2 Đi làm)
        // =========================================================================
        new(
            SkillCode: "WRITING",
            LevelCode: "N5",
            SortOrder: 11,
            Title: "Writing N5 · Thực hành viết cơ bản hằng ngày",
            Description: "Bộ đề tự luyện viết cấp độ cơ bản (N5): giới thiệu bản thân, nhật ký ngày thường và tin nhắn ngắn.",
            Prompts:
            [
                new(
                    "Giới thiệu bản thân khi vào lớp mới\nViết 4–5 câu giới thiệu tên, quê quán, nghề nghiệp/chuyên ngành và sở thích của bạn.\n\nTừ vựng gợi ý\n出身（しゅっしん）— quê quán\n趣味（しゅみ）— sở thích\n毎日（まいにち）— mỗi ngày",
                    "Mẫu tham khảo\nはじめまして。わたしはフイです。出身はベトナムのダナンです。今、大学でITを勉強しています。趣味は音楽を聞くことです。どうぞよろしくお願いします。\n\nTự kiểm tra\nThống nhất dùng です・ます; dùng ことです sau động từ thể từ điển khi nêu sở thích."),
                new(
                    "Nhật ký một ngày bận rộn\nViết 5 câu kể lịch sinh hoạt từ sáng đến tối theo thứ tự thời gian.\n\nTừ vựng gợi ý\n起きる（おきる）— thức dậy\nそれから — sau đó\n復習する（ふくしゅうする）— ôn tập",
                    "Mẫu tham khảo\nきょうは六時に起きました。朝ごはんを食べてから、自転車で学校へ行きました。午後五時まで勉強しました。それから、友だちと晩ごはんを食べました。夜は家で漢字を復習しました。\n\nTự kiểm tra\nKiểm tra đúng trợ từ に sau giờ, で sau phương tiện/nơi thực hiện hành động."),
                new(
                    "Nhắn tin rủ bạn đi uống cà phê cuối tuần\nViết tin nhắn 4–5 câu rủ bạn đi cà phê, nêu rõ ngày, giờ và điểm hẹn.\n\nTừ vựng gợi ý\nよかったら — nếu tiện\n駅の前（えきのまえ）— trước nhà ga\n返事（へんじ）— hồi âm",
                    "Mẫu tham khảo\n山田さん、こんにちは。ミンです。今週の土曜日、ひまですか。よかったら、いっしょにカフェへ行きませんか。午後二時に駅の前で会いましょう。返事を待っています。\n\nTự kiểm tra\nĐủ thông tin: người nhận, lời mời ～ませんか, thời gian, địa điểm."),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N4",
            SortOrder: 12,
            Title: "Writing N4 · Thực hành viết đời sống & thư từ",
            Description: "Bộ đề tự luyện viết cấp độ N4: kể lại chuyến đi, viết tin nhắn xin nghỉ/đổi lịch và kế hoạch học tập.",
            Prompts:
            [
                new(
                    "Kể lại một chuyến đi đáng nhớ\nViết 6–7 câu kể địa điểm, hoạt động đã làm, một chút sự cố/tương phản và cảm nhận của bạn.\n\nTừ vựng gợi ý\n景色（けしき）— phong cảnh\n思い出（おもいで）— kỷ niệm\n機会（きかい）— cơ hội",
                    "Mẫu tham khảo\n先月、家族とダラットへ旅行に行きました。初日は雨が降っていましたが、二日目は晴れました。きれいな花を見たり、おいしいコーヒーを飲んだりしました。景色がとてもよくて、いい思い出になりました。また機会があったら行きたいです。\n\nTự kiểm tra\nCó đủ mở–thân–kết, dùng đúng ～たり～たりしました và liên từ tương phản."),
                new(
                    "Nhắn tin xin nghỉ học vì bị sốt\nViết tin nhắn lịch sự 5–6 câu gửi giáo viên xin nghỉ buổi học hôm nay và hẹn nộp bài tập.\n\nTừ vựng gợi ý\n体調不良（たいちょうふりょう）— không khỏe\n欠席（けっせき）— vắng mặt\n提出する（ていしゅつする）— nộp bài",
                    "Mẫu tham khảo\n佐藤先生、お世話になっております。N4クラスのミンです。申し訳ありませんが、体調不良のため、本日の授業を欠席させていただきます。資料は後ほど確認し、宿題も明日までに提出いたします。よろしくお願いいたします。\n\nTự kiểm tra\nGhi rõ tên/lớp, lời xin lỗi, lý do ～のため và cam kết xem lại bài."),
                new(
                    "Thói quen học tiếng Nhật mỗi ngày\nViết 6 câu nêu mục tiêu của bạn, kỹ năng còn yếu và 2 thói quen đang duy trì.\n\nTừ vựng gợi ý\n目標（もくひょう）— mục tiêu\n苦手（にがて）— yếu, kém\n習慣（しゅうかん）— thói quen",
                    "Mẫu tham khảo\nわたしの目標は来年JLPT N3に合格することです。今は会話がまだ苦手なので、毎日十五分ぐらい声に出して練習するようにしています。また、語彙を増やすために、毎晩単語帳を復習しています。これからもあきらめずに続けるつもりです。\n\nTự kiểm tra\nSử dụng tự nhiên ～ようにしています, ～ために và ～つもりです."),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            SortOrder: 13,
            Title: "Writing N3 · Thực hành viết báo cáo & xin việc",
            Description: "Bộ đề tự luyện viết cấp độ N3: so sánh quan điểm, báo cáo công việc hằng ngày (日報) và viết đoạn 自己PR xin việc.",
            Prompts:
            [
                new(
                    "So sánh làm việc từ xa và làm tại văn phòng\nViết 7–8 câu nêu ưu điểm của từng hình thức rồi chốt quan điểm cá nhân.\n\nTừ vựng gợi ý\n利点（りてん）— ưu điểm\n課題（かだい）— vấn đề tồn đọng\n柔軟に（じゅうなんに）— linh hoạt",
                    "Mẫu tham khảo\n近年、在宅勤務と出社勤務のどちらがよいかよく議論されています。在宅勤務には通勤時間を省けるという利点があります。一方で、チーム内の相談がしにくいという課題もあります。したがって、業務内容に応じて両方を柔軟に組み合わせるべきだと考えます。\n\nTự kiểm tra\nPhân tích cân bằng hai mặt bằng 一方で, kết luận rõ bằng したがって."),
                new(
                    "Viết báo cáo công việc cuối ngày (日報)\nViết 1 bản 日報 gọn gàng gồm: 2 việc đã làm (kèm % tiến độ), 1 vấn đề cần lưu ý và kế hoạch ngày mai.\n\nTừ vựng gợi ý\n実施内容（じっしないよう）— nội dung thực hiện\n進行中（しんこうちゅう）— đang tiến hành\n完了（かんりょう）— hoàn tất",
                    "Mẫu tham khảo\n【本日の業務報告】ミン\n1. 本日の実施内容\n・画面デザインの修正（完了・100%）\n・結合テストの実施（進行中・60%）\n2. 課題\n・一部データの表示速度が遅いため、明日午前中に調査いたします。\n3. 明日の予定\n・結合テスト完了および報告書作成\n\nTự kiểm tra\nBố cục rõ 3 mục, câu ngắn gọn, có số % tiến độ cụ thể."),
                new(
                    "Viết đoạn 自己PR cho hồ sơ xin việc\nViết 6–8 câu nêu 1 điểm mạnh của bạn, dẫn chứng thực tế từ học tập/dự án và cách đóng góp cho công ty.\n\nTừ vựng gợi ý\n強み（つよみ）— thế mạnh\n貴社（きしゃ）— quý công ty (văn viết)\n貢献する（こうけんする）— đóng góp",
                    "Mẫu tham khảo\nわたしの強みは課題を整理して計画的に進める力です。大学のチーム開発で進行管理を担当し、毎朝の短い確認会を導入しました。その結果、大きな遅延なく予定どおりに発表できました。この経験を貴社の開発現場でも生かし、品質向上に貢献したいと考えております。\n\nTự kiểm tra\nDùng 貴社 (không dùng 御社 trong văn viết), có hành động và kết quả cụ thể."),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N2",
            SortOrder: 14,
            Title: "Writing N2 · Thực hành Business Email & công sở",
            Description: "Bộ đề tự luyện viết đi làm (N2): gửi biên bản họp, hẹn lịch trao đổi với khách hàng và viết email xin lỗi khắc phục sự cố.",
            Prompts:
            [
                new(
                    "Email gửi biên bản cuộc họp cho khách hàng\nViết 1 email chuẩn Nhật có 件名, lời chào khách hàng, thông báo đính kèm biên bản họp và câu kết mời phản hồi.\n\nTừ vựng gợi ý\n件名（けんめい）— tiêu đề email\n議事録（ぎじろく）— biên bản họp\n添付（てんぷ）— đính kèm",
                    "Mẫu tham khảo\n件名：【ご共有】本日のお打ち合わせ議事録について\n\n株式会社〇〇 佐藤様\nいつも大変お世話になっております。リキパス株式会社のミンです。\n本日はお忙しい中、お打ち合わせのお時間をいただき誠にありがとうございました。\n本日の議事録を添付いたしますので、ご確認のほどよろしくお願いいたします。\n修正点やご不明な点がございましたら、お気軽にお知らせください。\n引き続きよろしくお願いいたします。\n\nTự kiểm tra\nĐủ tiêu đề, 宛名, いつも大変お世話になっております, câu kết trang trọng."),
                new(
                    "Email đề xuất lịch họp với đối tác\nViết email dùng câu đệm お忙しいところ恐れ入りますが, đưa ra 2–3 khung giờ gợi ý và hẹn ngày phản hồi.\n\nTừ vựng gợi ý\n日程調整（にっていちょうせい）— điều phối lịch\n候補日（こうほび）— ngày đề xuất\n幸いです（さいわいです）— rất cảm kích nếu...",
                    "Mẫu tham khảo\n件名：【日程調整のお願い】次回進捗確認ミーティングについて\n\n〇〇様\nいつも大変お世話になっております。リキパスのミンです。\nお忙しいところ恐れ入りますが、次回ミーティングの日程を調整させていただきたく存じます。\n下記候補日よりご都合のよろしい日時をお知らせいただけますと幸いです。\n・12月18日（金）10:00〜11:00\n・12月21日（月）14:00〜15:00\nお手数ですが、12月17日（木）までにご返信いただけますでしょうか。\nよろしくお願いいたします。\n\nTự kiểm tra\nCó lời đệm, tối thiểu 2 khung giờ rõ thứ/giờ và mốc hạn phản hồi."),
                new(
                    "Email xin lỗi vì gửi nhầm bản báo giá cũ\nViết email xin lỗi khách hàng, nêu ngắn nguyên nhân, đính kèm bản đúng để thay thế và cam kết chống tái diễn.\n\nTừ vựng gợi ý\nお詫び（おわび）— lời xin lỗi\n差し替え（さしかえ）— thay thế bản mới\n再発防止（さいはつぼうし）— phòng tái diễn",
                    "Mẫu tham khảo\n件名：【お詫びと訂正】お見積書差し替えのお願い\n\n株式会社〇〇 佐藤様\nいつも大変お世話になっております。リキパスのミンです。\n先ほどお送りいたしましたお見積書に誤りがございましたこと、深くお詫び申し上げます。\n確認いたしましたところ、旧版ファイルを誤って添付してしまったことが原因でございました。\n正しいお見積書を本メールに添付いたしましたので、差し替えのほどお願い申し上げます。\n今後は送信前の二重チェックを徹底し、再発防止に努めてまいります。\nこの度は多大なご迷惑をおかけし、誠に申し訳ございませんでした。\n\nTự kiểm tra\nĐủ 4 bước: Xin lỗi → Nguyên nhân → Gửi bản đúng thay thế → Cam kết chống tái diễn."),
            ]),

        // =========================================================================
        // SELF-PRACTICE — SPEAKING BY LEVEL (N5 -> N2 Đi làm)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N5",
            SortOrder: 15,
            Title: "Speaking N5 · Thực hành nói cơ bản hằng ngày",
            Description: "Bộ đề tự luyện nói cấp độ cơ bản (N5): tự giới thiệu, gọi món tại quán ăn và hỏi đường tới nhà ga.",
            Prompts:
            [
                new(
                    "Giới thiệu bản thân trong 30 giây\nNói lời chào đầu, tên, quê quán, công việc/ngành học hiện tại và lời chào kết.\n\nTừ vựng gợi ý\nはじめまして / 出身（しゅっしん）/ よろしくお願いします",
                    "Mẫu tham khảo\nはじめまして。わたしはミンです。ベトナムから来ました。ITの会社で働いています。日本語を勉強しています。どうぞよろしくお願いします。\n\nTự kiểm tra\nPhát âm rõ trường âm và nhịp nghỉ cuối câu です・ます."),
                new(
                    "Gọi món tại quán ăn Nhật\nHỏi nhân viên món gợi ý, sau đó gọi 1 món chính, 1 đồ uống và hỏi giá tiền.\n\nTừ vựng gợi ý\nおすすめ / ～をください / いくらですか",
                    "Mẫu tham khảo\nすみません。おすすめは何ですか。じゃあ、ラーメンを一つとお茶を一つください。全部でいくらですか。\n\nTự kiểm tra\nDùng すみません khi gọi nhân viên và nói đúng số đếm 一つ・二つ."),
                new(
                    "Hỏi đường và thời gian đi bộ tới nhà ga\nMở lời lịch sự, hỏi nhà ga ở đâu và hỏi từ đây đi bộ mất khoảng bao nhiêu phút.\n\nTừ vựng gợi ý\nどこですか / 歩いて（あるいて）/ 何分ぐらいかかりますか",
                    "Mẫu tham khảo\nすみません。東京駅はどこですか。ここから歩いて何分ぐらいかかりますか。わかりました。ありがとうございます。\n\nTự kiểm tra\nLên giọng nhẹ ở cuối câu hỏi か và cảm ơn rõ ràng khi kết thúc."),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N4",
            SortOrder: 16,
            Title: "Speaking N4 · Thực hành nói giao tiếp đời sống",
            Description: "Bộ đề tự luyện nói cấp độ N4: rủ bạn & đổi lịch hẹn, nhờ giúp đỡ lịch sự và kể trải nghiệm cuối tuần.",
            Prompts:
            [
                new(
                    "Xin đổi lịch hẹn với đồng nghiệp\nXin lỗi vì thứ Sáu có việc đột xuất và đề xuất đổi sang chiều thứ Bảy.\n\nTừ vựng gợi ý\n都合が悪い（つごうがわるい）/ 変更する（へんこうする）",
                    "Mẫu tham khảo\nすみません、金曜日に急な用事が入ってしまって、ちょっと都合が悪いんです。土曜日の午後に変更してもいいですか。\n\nTự kiểm tra\nGiữ giọng điệu mềm mỏng, dùng ～んです để giải thích lý do tự nhiên."),
                new(
                    "Nhờ người hướng dẫn kiểm tra giúp tài liệu\nMở lời lịch sự, nhờ xem giúp tài liệu và xin phép ghi chú lại điểm cần sửa.\n\nTừ vựng gợi ý\n確認する（かくにんする）/ メモを取る / ～ていただけませんか",
                    "Mẫu tham khảo\nすみません、今少しよろしいでしょうか。この資料を確認していただけませんか。修正点があれば、メモを取ってもよろしいでしょうか。\n\nTự kiểm tra\nDùng đúng ～ていただけませんか và ～てもよろしいでしょうか."),
                new(
                    "Kể lại một ngày cuối tuần thú vị\nNói trong 45 giây kể bạn đã đi đâu, làm gì (ít nhất 2 việc) và cảm nhận của bạn.\n\nTừ vựng gợi ý\n～たり～たりしました / 景色（けしき）/ 楽しかった",
                    "Mẫu tham khảo\n先週の日曜日、友だちと海へ行きました。砂浜を散歩したり、おいしい魚を食べたりしました。少し暑かったですが、景色がとてもきれいだったので楽しかったです。\n\nTự kiểm tra\nChia đúng thể た trước たり và nối ý mạch lạc bằng が / ので."),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            SortOrder: 17,
            Title: "Speaking N3 · Thực hành phỏng vấn & công việc",
            Description: "Bộ đề tự luyện nói chuẩn bị đi làm (N3): trả lời phỏng vấn, báo cáo Horenso và tiếp nhận điện thoại công việc.",
            Prompts:
            [
                new(
                    "Trả lời câu hỏi phỏng vấn về điểm mạnh và lý do ứng tuyển\nNói trong 1 phút nêu 1 thế mạnh, ví dụ ngắn và lý do muốn đóng góp cho quý công ty.\n\nTừ vựng gợi ý\n御社（おんしゃ）/ 長所（ちょうしょ）/ 生かして / 貢献したい",
                    "Mẫu tham khảo\nわたしの長所は、周囲と協力しながら粘り強く取り組むことです。大学の開発プロジェクトでもチームで課題を解決しました。この経験を生かして、御社のサービス改善に貢献したいと考えております。\n\nTự kiểm tra\nDùng 御社 (không dùng 貴社 khi nói), kết câu trang trọng bằng と考えております."),
                new(
                    "Báo cáo tiến độ công việc theo Horenso\nXin phép cấp trên, báo kết luận tiến độ trước, sau đó nêu 1 điểm muốn xin ý kiến.\n\nTừ vựng gợi ý\n結論から申しますと / 進捗（しんちょく）/ 相談（そうだん）",
                    "Mẫu tham khảo\n鈴木さん、今よろしいでしょうか。A案件の進捗をご報告します。結論から申しますと、予定どおり本日中に完了する見込みです。仕様について一点だけご相談したいことがあるのですが、よろしいでしょうか。\n\nTự kiểm tra\nHỏi 今よろしいでしょうか trước khi nói và đưa kết luận ngay câu đầu."),
                new(
                    "Nghe điện thoại khách hàng khi đồng nghiệp vắng mặt\nChào đúng chuẩn công ty, thông báo đồng nghiệp đang rời chỗ ngồi và đề nghị ghi lại lời nhắn/gọi lại.\n\nTừ vựng gợi ý\nお世話になっております / 席を外す / 折り返し / 伝言",
                    "Mẫu tham khảo\nお電話ありがとうございます。リキパス株式会社のミンでございます。申し訳ございません、佐藤はただいま席を外しております。戻り次第、折り返しご連絡いたしましょうか。\n\nTự kiểm tra\nKhông nói もしもし; không gắn さん/様 sau tên đồng nghiệp công ty mình."),
            ]),

        new(
            SkillCode: "SPEAKING",
            LevelCode: "N2",
            SortOrder: 18,
            Title: "Speaking N2 · Thực hành nói công sở chuyên nghiệp",
            Description: "Bộ đề tự luyện nói đi làm nâng cao (N2): kính ngữ tiếp khách, phát biểu phản biện trong cuộc họp và xử lý sự cố với khách hàng.",
            Prompts:
            [
                new(
                    "Tiếp đón khách hàng và giới thiệu tài liệu bằng kính ngữ\nCảm ơn khách đã đến, mời khách xem tài liệu và báo rằng bạn sẽ gửi chi tiết qua email sau.\n\nTừ vựng gợi ý\nお越しいただく / ご覧ください / お送りいたします",
                    "Mẫu tham khảo\n本日はお忙しい中お越しいただき、誠にありがとうございます。本日の資料をご用意いたしましたので、どうぞご覧ください。詳細につきましては、後ほどメールでお送りいたします。\n\nTự kiểm tra\nPhân biệt chính xác Tôn kính ngữ cho khách (お越しいただく・ご覧) và Khiêm nhường ngữ cho mình (ご用意いたす・お送りいたす)."),
                new(
                    "Đưa ý kiến phản biện mềm và đề xuất trong cuộc họp\nCông nhận quan điểm trước đó, sau đó nêu góc nhìn về chi phí/thời gian và đề xuất giải pháp thực tế.\n\nTừ vựng gợi ý\nごもっとも / 一方で / ～の観点から / ～ではないでしょうか",
                    "Mẫu tham khảo\nただいまのご意見はごもっともだと存じます。一方で、開発期間とコストの観点から見ますと、まずは主要機能に絞ってリリースするのが現実的ではないでしょうか。\n\nTự kiểm tra\nGhi nhận ý kiến trước khi phản biện; kết đề xuất nhẹ nhàng bằng ではないでしょうか."),
                new(
                    "Xin lỗi khách hàng và báo phương án khắc phục sự cố\nXin lỗi chân thành vì lỗi dữ liệu, báo mốc giờ hoàn tất bản sửa và cam kết biện pháp chống tái diễn.\n\nTừ vựng gợi ý\n多大なご迷惑 / 原因（げんいん）/ 本日17時までに / 再発防止",
                    "Mẫu tham khảo\nこの度は多大なご迷惑をおかけし、大変申し訳ございません。現在原因を特定しており、本日17時までに修正版をご提出いたします。再発防止のため、今後は二重チェックを徹底いたします。\n\nTự kiểm tra\nXin lỗi trước tiên, không đổ lỗi hoàn cảnh, nêu rõ mốc thời gian cam kết."),
            ]),

        // =========================================================================
        // SELF-PRACTICE — CHUYỂN ĐỔI 3 SẮC THÁI (Bạn bè ↔ Lịch sự ↔ Kính ngữ)
        // =========================================================================
        new(
            SkillCode: "SPEAKING",
            LevelCode: "N3",
            SortOrder: 19,
            Title: "Speaking · Luyện chuyển đổi 3 sắc thái (Bạn bè ↔ Lịch sự ↔ Kính ngữ)",
            Description: "Thực hành nói cùng một tình huống cho 3 đối tượng khác nhau: bạn thân (タメ口), người mới quen/đồng nghiệp (丁寧語) và người lớn tuổi/cấp trên (敬語).",
            Prompts:
            [
                new(
                    "Mời ăn / uống theo 3 đối tượng\nHãy nói câu mời uống trà và ăn bánh cho: (1) Bạn thân, (2) Đồng nghiệp mới, (3) Người lớn tuổi hoặc cấp trên.\n\nTừ vựng gợi ý\n食べる・飲む / 召し上がる（めしあがる）/ よかったら・どうぞ",
                    "Mẫu tham khảo\n(1) Bạn thân: 「お茶とお菓子買ってきたよ！よかったら食べてね。」\n(2) Lịch sự: 「お茶とお菓子を用意しました。よかったらどうぞ食べてください。」\n(3) Kính ngữ (cấp trên/người lớn): 「温かいお茶とお菓子をご用意いたしました。どうぞ召し上がってください。」\n\nTự kiểm tra\nDùng 召し上がる cho người lớn tuổi/cấp trên; dùng thể thường tự nhiên với bạn thân."),
                new(
                    "Hỏi lịch rảnh và hẹn gặp theo 3 đối tượng\nHỏi xem ngày mai đối phương có rảnh không để trao đổi 15 phút: (1) Với bạn thân, (2) Với đồng nghiệp, (3) Với cấp trên.\n\nTừ vựng gợi ý\nひま？ / お時間ありますか / ご都合はいかがでしょうか",
                    "Mẫu tham khảo\n(1) Bạn thân: 「ねえ、明日ちょっとひま？15分ぐらい話せる？」\n(2) Lịch sự: 「すみません、明日15分ほどお時間ありますか。少しお話ししたいです。」\n(3) Kính ngữ (cấp trên): 「お忙しいところ恐れ入りますが、明日15分ほどご都合はいかがでしょうか。一点ご相談させていただきたいのですが。」\n\nTự kiểm tra\nKhông dùng ひま với cấp trên/người lớn tuổi; dùng ご都合はいかがでしょうか."),
                new(
                    "Nhờ xem giúp tài liệu theo 3 đối tượng\nNhờ đối phương kiểm tra giúp bản thảo: (1) Bạn thân, (2) Đồng nghiệp, (3) Cấp trên.\n\nTừ vựng gợi ý\n見てくれる？ / 確認してもらえますか / ご確認いただけますでしょうか",
                    "Mẫu tham khảo\n(1) Bạn thân: 「ごめん、この資料ちょっと見てくれる？」\n(2) Lịch sự: 「すみませんが、こちらの資料を確認してもらえますか。」\n(3) Kính ngữ (cấp trên): 「お忙しいところ恐縮ですが、こちらの資料をご確認いただけますでしょうか。」\n\nTự kiểm tra\nKiểm tra mức độ lịch sự tăng dần: ～てくれる？ → ～てもらえますか → ～いただけますでしょうか."),
            ]),

        new(
            SkillCode: "WRITING",
            LevelCode: "N3",
            SortOrder: 20,
            Title: "Writing · Luyện chuyển đổi 3 văn phong (Bạn bè ↔ Lịch sự ↔ Kính ngữ)",
            Description: "Thực hành viết cùng một thông điệp theo 3 mức độ: tin nhắn thân mật cho bạn bè, tin nhắn lịch sự và email kính ngữ cho người lớn tuổi/cấp trên.",
            Prompts:
            [
                new(
                    "Báo đến muộn 10 phút vì tàu trễ (2 văn phong)\nViết 2 phiên bản tin nhắn: (1) Gửi bạn thân hẹn đi chơi, (2) Gửi cấp trên trước cuộc họp.\n\nTừ vựng gợi ý\n遅れそう / 遅延（ちえん）/ 見込みでございます / 申し訳ございません",
                    "Mẫu tham khảo\n(1) Bạn thân:\nごめん！電車が遅れてて、10分ぐらい遅れそう。先にカフェに入っててね！\n\n(2) Cấp trên:\n大変申し訳ございません。電車の遅延により、10分ほど到着が遅れる見込みでございます。お待たせしてしまい恐縮ですが、何卒よろしくお願いいたします。\n\nTự kiểm tra\nTách bạch rõ ごめん vs 大変申し訳ございません; không trộn lẫn thể thường với kính ngữ."),
                new(
                    "Cảm ơn sau khi được mời ăn / được giúp đỡ (2 văn phong)\nViết 2 tin nhắn cảm ơn: (1) Gửi bạn thân, (2) Gửi người lớn tuổi hoặc sếp đã mời bữa trưa.\n\nTừ vựng gợi ý\nありがとう・助かった / ごちそうさまでした / 誠にありがとうございます",
                    "Mẫu tham khảo\n(1) Bạn thân:\n今日は本当にありがとう！すごく美味しかったし、楽しかったよ。また遊ぼうね！\n\n(2) Người lớn tuổi / Cấp trên:\n〇〇様、本日は素敵なお食事をごちそうになり、誠にありがとうございました。とても貴重なお話も伺えて大変勉強になりました。今後ともどうぞよろしくお願いいたします。\n\nTự kiểm tra\nDùng 伺う (nghe lời khuyên của bề trên) và 誠にありがとうございました."),
                new(
                    "Sửa 3 câu dùng sai văn phong / kính ngữ kép\nHãy viết lại đúng 3 câu sau khi gửi cho cấp trên:\n1. 社長、明日ひまですか。\n2. 部長がおっしゃられた資料をご覧になりました。\n3. ちょっと待っててね。",
                    "Mẫu tham khảo\n1. 社長、明日のご都合はいかがでしょうか。\n2. 部長がおっしゃった資料を拝見いたしました。\n3. 大変恐れ入りますが、少々お待ちいただけますでしょうか。\n\nTự kiểm tra\nSửa lỗi ひま, bỏ kính ngữ kép おっしゃられた → おっしゃった, đổi ご覧になる (của mình) → 拝見いたしました."),
            ]),
    ];
}
