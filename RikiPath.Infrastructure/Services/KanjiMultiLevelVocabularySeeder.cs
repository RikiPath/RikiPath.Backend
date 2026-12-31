using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Infrastructure.Services;

/// <summary>
/// Idempotent seeder (Development startup) that:
/// 1. Repairs published Kanji records missing any ContentLevelMapping.
/// 2. Seeds multi-level Japanese vocabularies across JLPT (N5–N2), Kanken (10-kyu–5-kyu), and JSST (LV1-3–LV9-10)
///    so each Kanji illustrates how its words span multiple levels for every certificate.
/// 3. Synchronizes Kanji ContentLevelMappings across all active certificates (JLPT, Kanken, JSST)
///    from all published vocabularies containing that Kanji character.
/// Uses existing Kanji, Vocabulary, and ContentLevelMapping entities — no new tables or migrations required.
/// </summary>
public sealed class KanjiMultiLevelVocabularySeeder(
    AppDbContext db,
    ILogger<KanjiMultiLevelVocabularySeeder> logger)
{
    public sealed record SeedResult(
        bool SchemaReady,
        int VocabulariesAdded,
        int VocabLevelMappingsAdded,
        int KanjiLevelMappingsAdded);

    private sealed record VocabSeed(
        string Word,
        string Reading,
        string Meaning,
        string LevelCode,
        string? ExampleSentence = null,
        string? ExampleMeaning = null);

    // Authentic Kanken 10-kyu (Grade 1 Kyōiku Kanji, 80 foundational characters)
    private static readonly HashSet<string> Kanken10KyuChars = new(StringComparer.Ordinal)
    {
        "一", "右", "雨", "円", "王", "音", "下", "火", "花", "貝",
        "学", "気", "九", "休", "玉", "金", "空", "月", "犬", "見",
        "五", "口", "校", "左", "三", "山", "子", "四", "糸", "字",
        "耳", "七", "車", "手", "十", "出", "女", "小", "上", "森",
        "人", "水", "正", "生", "青", "夕", "石", "赤", "千", "川",
        "先", "早", "草", "足", "村", "大", "男", "竹", "中", "虫",
        "町", "天", "田", "土", "二", "日", "入", "年", "白", "八",
        "百", "文", "木", "本", "名", "目", "立", "力", "林", "六",
    };

    // Authentic Kanken 9-kyu (Grade 2 Kyōiku Kanji) subset present in our library
    private static readonly HashSet<string> Kanken9KyuChars = new(StringComparer.Ordinal)
    {
        "交", "会", "体", "何", "作", "内", "冬", "切", "前", "友",
        "古", "合", "地", "場", "夏", "家", "新", "明", "春", "時",
        "曜", "書", "朝", "毎", "池", "海", "母", "父", "用", "社",
        "秋", "行", "親", "記", "話", "読", "買", "走", "近", "週",
        "長", "間", "電", "食", "馬", "魚", "鳴", "今", "後", "止",
        "歩", "園", "図", "室", "組", "線", "自", "野", "茶", "答",
    };

    // Maps a JLPT level code to equivalent Kanken & JSST level codes (per CertificateLevelConfig descriptions).
    private static IEnumerable<string> GetEquivalentCertificateLevelCodes(string jlptCode, string? singleKanjiChar = null)
    {
        switch (jlptCode.Trim().ToUpperInvariant())
        {
            case "N5":
                yield return "LV1-3";
                if (!string.IsNullOrEmpty(singleKanjiChar) && Kanken10KyuChars.Contains(singleKanjiChar))
                    yield return "10-kyu";
                else if (!string.IsNullOrEmpty(singleKanjiChar) && Kanken9KyuChars.Contains(singleKanjiChar))
                    yield return "9-kyu";
                else
                    yield return "10-kyu";
                break;
            case "N4":
                yield return "LV4-6";
                yield return "9-kyu";
                yield return "8-kyu";
                break;
            case "N3":
                yield return "LV7-8";
                yield return "7-kyu";
                yield return "6-kyu";
                break;
            case "N2":
            case "N1":
                yield return "LV9-10";
                yield return "5-kyu";
                break;
        }
    }

    // Primary JLPT levels for the 35 published Kanjis that currently have no ContentLevelMapping.
    private static readonly IReadOnlyDictionary<string, string[]> FallbackKanjiLevels =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["今"] = ["N5"],
            ["大"] = ["N5"],
            ["行"] = ["N5"],
            ["見"] = ["N5"],
            ["話"] = ["N5"],
            ["読"] = ["N5"],
            ["後"] = ["N5"],
            ["朝"] = ["N5"],
            ["体"] = ["N4"],
            ["地"] = ["N4"],
            ["屋"] = ["N4"],
            ["待"] = ["N4"],
            ["持"] = ["N4"],
            ["貸"] = ["N4"],
            ["近"] = ["N4"],
            ["験"] = ["N4"],
            ["初"] = ["N3"],
            ["印"] = ["N3"],
            ["告"] = ["N3"],
            ["報"] = ["N3"],
            ["最"] = ["N3"],
            ["演"] = ["N3"],
            ["結"] = ["N3"],
            ["評"] = ["N3"],
            ["議"] = ["N3"],
            ["適"] = ["N3"],
            ["部"] = ["N3"],
            ["修"] = ["N2"],
            ["刷"] = ["N2"],
            ["域"] = ["N2"],
            ["帳"] = ["N2"],
            ["延"] = ["N2"],
            ["拡"] = ["N2"],
            ["提"] = ["N2"],
            ["改"] = ["N2"],
        };

    private static readonly VocabSeed[] MultiLevelVocabularies =
    [
        // ===== 人 (Nhân - N5, N4, N3, N2) =====
        new("人", "ひと", "Người", "N5", "あの人は親切です。", "Người kia rất tốt bụng."),
        new("日本人", "にほんじん", "Người Nhật", "N5", "私の友達は日本人です。", "Bạn của tôi là người Nhật."),
        new("一人", "ひとり", "Một người", "N5", "一人で東京へ行きました。", "Tôi đã đi Tokyo một mình."),
        new("人口", "じんこう", "Dân số", "N4", "日本の人口は減少しています。", "Dân số Nhật Bản đang giảm."),
        new("人気", "にんき", "Được yêu thích, nổi tiếng", "N4", "この店は若者に人気があります。", "Quán này rất được giới trẻ yêu thích."),
        new("人間", "にんげん", "Con người", "N3", "人間は誰でも失敗します。", "Con người ai cũng có lúc mắc lỗi."),
        new("人生", "じんせい", "Cuộc đời", "N3", "人生は一度きりです。", "Cuộc đời chỉ có một lần."),
        new("個人", "こじん", "Cá nhân", "N3", "個人情報を大切にしましょう。", "Hãy bảo vệ thông tin cá nhân."),
        new("人物", "じんぶつ", "Nhân vật", "N2", "歴史上の重要な人物を調べました。", "Tôi đã tìm hiểu về một nhân vật lịch sử quan trọng."),
        new("人材", "じんざい", "Nhân tài, nguồn nhân lực", "N2", "優秀な人材を募集しています。", "Công ty đang tuyển dụng nhân tài."),

        // ===== 日 (Nhật - N5, N4, N3, N2) =====
        new("日", "ひ", "Ngày; mặt trời", "N5", "今日はいい日ですね。", "Hôm nay là một ngày đẹp trời nhỉ."),
        new("毎日", "まいにち", "Mỗi ngày", "N5", "毎日日本語を勉強しています。", "Tôi học tiếng Nhật mỗi ngày."),
        new("今日", "きょう", "Hôm nay", "N5", "今日は休みです。", "Hôm nay là ngày nghỉ."),
        new("日曜日", "にちようび", "Chủ nhật", "N5", "日曜日に映画を見ます。", "Chủ nhật tôi sẽ xem phim."),
        new("日記", "にっき", "Nhật ký", "N4", "毎晩日本語で日記を書きます。", "Mỗi tối tôi viết nhật ký bằng tiếng Nhật."),
        new("平日", "へいじつ", "Ngày thường (thứ 2–6)", "N3", "平日は仕事で忙しいです。", "Ngày thường tôi bận công việc."),
        new("日常", "にちじょう", "Hằng ngày, đời thường", "N3", "日常会話を練習しています。", "Tôi đang luyện hội thoại hằng ngày."),
        new("日程", "にってい", "Lịch trình, kế hoạch ngày", "N2", "会議の日程を調整します。", "Tôi sẽ điều chỉnh lịch trình cuộc họp."),

        // ===== 月 (Nguyệt - N5, N4, N3, N2) =====
        new("月", "つき", "Mặt trăng; tháng", "N5", "今夜は月がきれいですね。", "Tối nay trăng đẹp quá nhỉ."),
        new("今月", "こんげつ", "Tháng này", "N5", "今月の予定を確認します。", "Tôi kiểm tra lịch tháng này."),
        new("毎月", "まいつき", "Hằng tháng", "N5", "毎月貯金しています。", "Tôi tiết kiệm tiền hằng tháng."),
        new("正月", "しょうがつ", "Tết dương lịch (Nhật Bản)", "N4", "正月に家族と集まります。", "Dịp Tết tôi sum họp cùng gia đình."),
        new("満月", "まんげつ", "Trăng tròn", "N3", "空に大きな満月が出ています。", "Trên bầu trời có vầng trăng tròn lớn."),
        new("月末", "げつまつ", "Cuối tháng", "N2", "月末までに報告書を提出してください。", "Vui lòng nộp báo cáo trước cuối tháng."),

        // ===== 火 / 水 / 木 / 土 (Ngũ hành - N5, N4, N3, N2) =====
        new("火", "ひ", "Lửa", "N5", "火に気をつけてください。", "Hãy cẩn thận với lửa."),
        new("火曜日", "かようび", "Thứ ba", "N5", "火曜日にテストがあります。", "Thứ ba có bài kiểm tra."),
        new("火事", "かじ", "Hỏa hoạn, vụ cháy", "N4", "昨日近くで火事がありました。", "Hôm qua gần đây có vụ cháy."),
        new("花火", "はなび", "Pháo hoa", "N4", "夏祭りで花火を見ました。", "Tôi đã xem pháo hoa ở lễ hội mùa hè."),
        new("火山", "かざん", "Núi lửa", "N3", "富士山は美しい火山です。", "Núi Phú Sĩ là một ngọn núi lửa tuyệt đẹp."),
        new("消火", "しょうか", "Chữa cháy, dập lửa", "N2", "消火訓練に参加しました。", "Tôi đã tham gia diễn tập chữa cháy."),

        new("水", "みず", "Nước", "N5", "冷たい水をください。", "Cho tôi một cốc nước lạnh."),
        new("水曜日", "すいようび", "Thứ tư", "N5", "水曜日はジムへ行きます。", "Thứ tư tôi đi tập gym."),
        new("水泳", "すいえい", "Bơi lội", "N4", "夏は水泳が気持ちいいです。", "Mùa hè đi bơi rất sảng khoái."),
        new("水道", "すいどう", "Nước máy, hệ thống cấp nước", "N4", "日本の水道水は飲めます。", "Nước máy ở Nhật có thể uống được."),
        new("水準", "すいじゅん", "Mức độ, tiêu chuẩn", "N2", "高い水準を維持しています。", "Duy trì tiêu chuẩn ở mức cao."),

        new("木", "き", "Cây, gỗ", "N5", "公園に大きな木があります。", "Trong công viên có một cái cây lớn."),
        new("木曜日", "もくようび", "Thứ năm", "N5", "木曜日に会議があります。", "Thứ năm có cuộc họp."),
        new("並木", "なみき", "Hàng cây ven đường", "N3", "桜並木を歩きました。", "Tôi đã đi dạo dọc hàng cây hoa anh đào."),
        new("木材", "もくざい", "Gỗ xây dựng, vật liệu gỗ", "N2", "この家は上質な木材で建てられました。", "Ngôi nhà này được xây bằng gỗ chất lượng cao."),

        new("土", "つち", "Đất", "N5", "庭の土を掘りました。", "Tôi đã đào đất trong vườn."),
        new("土曜日", "どようび", "Thứ bảy", "N5", "土曜日に友達と会います。", "Thứ bảy tôi gặp bạn bè."),
        new("土地", "とち", "Đất đai, mảnh đất", "N3", "駅前の土地は値段が高いです。", "Đất trước nhà ga có giá rất cao."),
        new("土産", "みやげ", "Quà lưu niệm, đặc sản", "N4", "旅行のお土産を買いました。", "Tôi đã mua quà lưu niệm chuyến du lịch."),
        new("国土", "こくど", "Lãnh thổ quốc gia", "N2", "日本の国土の多くは山地です。", "Phần lớn lãnh thổ Nhật Bản là đồi núi."),

        // ===== 山 / 川 / 上 / 下 / 中 (N5–N2) =====
        new("山", "やま", "Núi", "N5", "週末に山へ登ります。", "Cuối tuần tôi đi leo núi."),
        new("登山", "とざん", "Leo núi", "N3", "秋は登山にぴったりの季節です。", "Mùa thu là mùa lý tưởng để leo núi."),
        new("山地", "さんち", "Vùng núi", "N2", "山地では気温が低くなります。", "Ở vùng núi nhiệt độ thường thấp."),

        new("川", "かわ", "Sông", "N5", "きれいな川が流れています。", "Một con sông trong xanh đang chảy."),
        new("河川", "かせん", "Sông ngòi", "N2", "大雨で河川の水位が上がりました。", "Mực nước sông ngòi dâng cao do mưa lớn."),

        new("上", "うえ", "Trên, phía trên", "N5", "机の上に本があります。", "Trên bàn có quyển sách."),
        new("上手", "じょうず", "Giỏi, khéo léo", "N5", "日本語がとても上手ですね。", "Bạn nói tiếng Nhật giỏi quá."),
        new("以上", "いじょう", "Trở lên, hơn", "N4", "毎日30分以上勉強します。", "Tôi học hơn 30 phút mỗi ngày."),
        new("上達", "じょうたつ", "Tiến bộ, thành thạo", "N3", "練習すれば必ず上達します。", "Cứ luyện tập chắc chắn sẽ tiến bộ."),
        new("上昇", "じょうしょう", "Tăng lên, đi lên", "N2", "物価が少しずつ上昇しています。", "Giá cả đang tăng dần lên."),

        new("下", "した", "Dưới, phía dưới", "N5", "椅子の下に猫がいます。", "Có con mèo ở dưới ghế."),
        new("下手", "へた", "Kém, vụng về", "N5", "歌はあまり上手ではなく下手です。", "Tôi hát khá dở."),
        new("以下", "いか", "Trở xuống, dưới đây", "N4", "以下の点にご注意ください。", "Vui lòng lưu ý những điểm dưới đây."),
        new("地下", "ちか", "Dưới lòng đất, tầng hầm", "N4", "地下鉄で会社へ行きます。", "Tôi đi làm bằng tàu điện ngầm."),
        new("低下", "ていか", "Suy giảm, hạ xuống", "N2", "集中力が低下しています。", "Khả năng tập trung đang suy giảm."),

        new("中", "なか", "Bên trong, ở giữa", "N5", "かばんの中に財布があります。", "Trong cặp có ví tiền."),
        new("中学校", "ちゅうがっこう", "Trường trung học cơ sở", "N4", "弟は中学校に通っています。", "Em trai tôi đang học trường THCS."),
        new("中心", "ちゅうしん", "Trung tâm", "N3", "街の中心に大きな駅があります。", "Ở trung tâm thành phố có nhà ga lớn."),
        new("中止", "ちゅうし", "Hủy bỏ, đình chỉ", "N3", "雨のため試合は中止になりました。", "Trận đấu bị hủy vì trời mưa."),
        new("集中", "しゅうちゅう", "Tập trung", "N3", "勉強に集中してください。", "Hãy tập trung vào việc học."),
        new("途中", "とちゅう", "Giữa chừng, trên đường đi", "N4", "駅の途中で友達に会いました。", "Trên đường ra ga tôi gặp bạn."),

        // ===== 学 / 生 / 先 / 校 / 本 (N5–N2) =====
        new("学生", "がくせい", "Học sinh, sinh viên", "N5", "私は大学生です。", "Tôi là sinh viên đại học."),
        new("大学", "だいがく", "Đại học", "N5", "大学で経済を学んでいます。", "Tôi học kinh tế ở đại học."),
        new("学校", "がっこう", "Trường học", "N5", "毎日学校へ通っています。", "Mỗi ngày tôi đều đến trường."),
        new("入学", "にゅうがく", "Nhập học", "N4", "四月に大学に入学しました。", "Tôi đã nhập học đại học vào tháng 4."),
        new("留学", "りゅうがく", "Du học", "N4", "来年日本へ留学したいです。", "Năm sau tôi muốn đi du học Nhật Bản."),
        new("学習", "がくしゅう", "Học tập, trau dồi", "N3", "毎日計画的に学習しています。", "Tôi học tập có kế hoạch mỗi ngày."),
        new("科学", "かがく", "Khoa học", "N4", "科学技術が急速に発展しています。", "Khoa học công nghệ đang phát triển nhanh chóng."),
        new("学歴", "がくれき", "Học vấn, bằng cấp", "N2", "履歴書に学歴を記入します。", "Ghi quá trình học vấn vào sơ yếu lý lịch."),

        new("先生", "せんせい", "Giáo viên, thầy/cô", "N5", "先生に質問しました。", "Tôi đã hỏi thầy/cô giáo."),
        new("先月", "せんげつ", "Tháng trước", "N5", "先月引っ越しました。", "Tháng trước tôi đã chuyển nhà."),
        new("先週", "せんしゅう", "Tuần trước", "N5", "先週京都へ行きました。", "Tuần trước tôi đã đi Kyoto."),
        new("先輩", "せんぱい", "Tiền bối, đàn anh/chị", "N4", "職場の先輩に相談しました。", "Tôi đã trao đổi với anh/chị đi trước ở công ty."),
        new("優先", "ゆうせん", "Ưu tiên", "N2", "安全を最優先に考えます。", "Đặt sự an toàn lên ưu tiên hàng đầu."),

        new("本", "ほん", "Sách", "N5", "図書館で本を借りました。", "Tôi đã mượn sách ở thư viện."),
        new("本当", "ほんとう", "Sự thật, thật sự", "N5", "本当のことを教えてください。", "Hãy nói cho tôi biết sự thật."),
        new("基本", "きほん", "Cơ bản, nền tảng", "N3", "まずは基本文法を固めましょう。", "Trước hết hãy nắm chắc ngữ pháp cơ bản."),
        new("本格的", "ほんかくてき", "Chính thức, bài bản, chuyên sâu", "N2", "今年から本格的に日本語を学びます。", "Từ năm nay tôi sẽ học tiếng Nhật một cách bài bản."),

        // ===== 会 / 社 / 国 / 年 / 時 / 今 (N5–N2) =====
        new("会社", "かいしゃ", "Công ty", "N5", "電車で会社へ行きます。", "Tôi đi làm công ty bằng tàu điện."),
        new("会話", "かいわ", "Hội thoại, giao tiếp", "N4", "日本語の会話力を伸ばしたいです。", "Tôi muốn nâng cao khả năng hội thoại tiếng Nhật."),
        new("会議", "かいぎ", "Cuộc họp", "N4", "午後2時から会議が始まります。", "Cuộc họp bắt đầu từ 2 giờ chiều."),
        new("社会", "しゃかい", "Xã hội", "N4", "社会の問題について考えます。", "Suy nghĩ về các vấn đề của xã hội."),
        new("機会", "きかい", "Cơ hội", "N4", "日本語を話す機会を増やしたいです。", "Tôi muốn tăng thêm cơ hội nói tiếng Nhật."),
        new("会計", "かいけい", "Kế toán; thanh toán", "N2", "お会計をお願いします。", "Cho tôi thanh toán ạ."),

        new("時間", "じかん", "Thời gian, tiếng đồng hồ", "N5", "毎日1時間勉強します。", "Mỗi ngày tôi học 1 tiếng."),
        new("時々", "ときどき", "Thỉnh thoảng", "N5", "時々映画を見に行きます。", "Thỉnh thoảng tôi đi xem phim."),
        new("時代", "じだい", "Thời đại", "N4", "時代とともに生活が変わります。", "Cuộc sống thay đổi theo thời đại."),
        new("一時", "いちじ", "Tạm thời; 1 giờ", "N3", "一時的に雨が強くなりました。", "Trời tạm thời mưa to lên."),
        new("日時", "にちじ", "Ngày giờ", "N2", "面談の日時をお知らせします。", "Tôi xin thông báo ngày giờ phỏng vấn."),

        new("今", "いま", "Bây giờ", "N5", "今、何をしていますか。", "Bây giờ bạn đang làm gì?"),
        new("今年", "ことし", "Năm nay", "N5", "今年N3に合格したいです。", "Năm nay tôi muốn đỗ N3."),
        new("今度", "こんど", "Lần này, lần tới", "N4", "今度一緒に食事しましょう。", "Lần tới chúng ta cùng đi ăn nhé."),
        new("今後", "こんご", "Từ nay về sau, trong tương lai", "N3", "今後の計画を立てましょう。", "Hãy lập kế hoạch cho thời gian tới."),

        // ===== 大 / 小 / 新 / 古 / 高 / 明 (N5–N2) =====
        new("大きい", "おおきい", "To, lớn", "N5", "大きな声で読んでください。", "Hãy đọc bằng giọng lớn."),
        new("大切", "たいせつ", "Quan trọng, quý giá", "N4", "健康が一番大切です。", "Sức khỏe là quan trọng nhất."),
        new("大変", "たいへん", "Vất vả, rất", "N5", "仕事が大変ですがやりがいがあります。", "Công việc vất vả nhưng rất đáng giá."),
        new("拡大", "かくだい", "Mở rộng, phóng to", "N2", "事業を海外へ拡大しています。", "Doanh nghiệp đang mở rộng ra nước ngoài."),
        new("最大", "さいだい", "Lớn nhất, tối đa", "N3", "最大限の努力をします。", "Tôi sẽ nỗ lực tối đa."),

        new("新しい", "あたらしい", "Mới", "N5", "新しいノートを買いました。", "Tôi đã mua một quyển vở mới."),
        new("新聞", "しんぶん", "Báo giấy", "N5", "毎朝新聞を読みます。", "Mỗi sáng tôi đều đọc báo."),
        new("最新", "さいしん", "Mới nhất", "N3", "最新のニュースを確認します。", "Kiểm tra tin tức mới nhất."),
        new("更新", "こうしん", "Gia hạn, cập nhật mới", "N2", "パスワードを定期的に更新します。", "Cập nhật mật khẩu định kỳ."),

        new("古い", "ふるい", "Cũ, cổ", "N5", "京都には古いお寺が多いです。", "Ở Kyoto có nhiều ngôi chùa cổ."),
        new("中古", "ちゅうこ", "Đồ cũ, đã qua sử dụng", "N3", "中古のパソコンを買いました。", "Tôi đã mua một chiếc máy tính cũ."),

        new("明るい", "あかるい", "Sáng sủa, vui vẻ", "N5", "彼女はいつも明るい性格です。", "Cô ấy luôn có tính cách tươi sáng."),
        new("明日", "あした", "Ngày mai", "N5", "明日は早く起きます。", "Ngày mai tôi sẽ dậy sớm."),
        new("説明", "せつめい", "Giải thích", "N4", "分かりやすく説明してください。", "Hãy giải thích thật dễ hiểu."),
        new("証明", "しょうめい", "Chứng minh, giấy chứng nhận", "N3", "本人確認の証明書が必要です。", "Cần giấy tờ chứng minh nhân thân."),
        new("明確", "めいかく", "Rõ ràng, minh bạch", "N2", "目標を明確にしましょう。", "Hãy xác định rõ ràng mục tiêu."),

        // ===== 行 / 見 / 話 / 読 / 書 / 食 / 飲 (N5–N2) =====
        new("行く", "いく", "Đi", "N5", "学校へ行きます。", "Tôi đi đến trường."),
        new("銀行", "ぎんこう", "Ngân hàng", "N5", "銀行でお金を下ろします。", "Tôi rút tiền ở ngân hàng."),
        new("旅行", "りょこう", "Du lịch", "N5", "家族と旅行に行きました。", "Tôi đã đi du lịch cùng gia đình."),
        new("行動", "こうどう", "Hành động", "N3", "計画通りに行動します。", "Hành động theo đúng kế hoạch."),
        new("実行", "じっこう", "Thực hiện, thi hành", "N3", "決めたことをすぐ実行します。", "Thực hiện ngay điều đã quyết định."),
        new("発行", "はっこう", "Phát hành", "N2", "証明書を発行してもらいました。", "Tôi đã xin cấp giấy chứng nhận."),

        new("見る", "みる", "Xem, nhìn", "N5", "毎晩ニュースを見ます。", "Mỗi tối tôi đều xem thời sự."),
        new("意見", "いけん", "Ý kiến", "N4", "会議で自分の意見を述べました。", "Tôi đã trình bày ý kiến của mình trong cuộc họp."),
        new("見学", "けんがく", "Tham quan học tập", "N4", "工場を見学しました。", "Tôi đã đi tham quan nhà máy."),
        new("発見", "はっけん", "Phát hiện", "N3", "新しい方法を発見しました。", "Tôi đã phát hiện ra phương pháp mới."),
        new("見解", "けんかい", "Quan điểm, nhận định", "N2", "専門家の見解を聞きました。", "Tôi đã lắng nghe nhận định của chuyên gia."),

        new("話す", "はなす", "Nói chuyện", "N5", "先生と日本語で話しました。", "Tôi đã nói chuyện bằng tiếng Nhật với thầy."),
        new("電話", "でんわ", "Điện thoại", "N5", "後で電話をかけます。", "Lát nữa tôi sẽ gọi điện."),
        new("話題", "わだい", "Chủ đề, đề tài", "N3", "その映画はいま話題になっています。", "Bộ phim đó đang là chủ đề bàn tán."),

        new("読む", "よむ", "Đọc", "N5", "寝る前に本を読みます。", "Tôi đọc sách trước khi ngủ."),
        new("読書", "どくしょ", "Việc đọc sách", "N4", "趣味は読書です。", "Sở thích của tôi là đọc sách."),
        new("読解", "どっかい", "Đọc hiểu", "N3", "JLPTの読解問題を毎日練習します。", "Tôi luyện bài đọc hiểu JLPT mỗi ngày."),

        new("書く", "かく", "Viết", "N5", "漢字を丁寧に書きます。", "Tôi viết chữ Hán thật cẩn thận."),
        new("辞書", "じしょ", "Từ điển", "N5", "分からない言葉は辞書で調べます。", "Từ không biết thì tra bằng từ điển."),
        new("図書館", "としょかん", "Thư viện", "N5", "図書館は静かで勉強しやすいです。", "Thư viện yên tĩnh và dễ học."),
        new("書類", "しょるい", "Tài liệu, hồ sơ", "N3", "必要な書類を準備してください。", "Vui lòng chuẩn bị các hồ sơ cần thiết."),
        new("報告書", "ほうこくしょ", "Bản báo cáo", "N2", "調査の報告書を作成しました。", "Tôi đã lập bản báo cáo khảo sát."),

        new("食べる", "たべる", "Ăn", "N5", "朝ごはんを食べました。", "Tôi đã ăn sáng rồi."),
        new("食事", "しょくじ", "Bữa ăn, dùng bữa", "N4", "みんなで楽しく食事しました。", "Mọi người đã dùng bữa rất vui vẻ."),
        new("食堂", "しょくどう", "Nhà ăn, căng tin", "N5", "大学の食堂は安くて美味しいです。", "Căng tin đại học vừa rẻ vừa ngon."),
        new("食料", "しょくりょう", "Lương thực, thực phẩm", "N3", "食料を十分に備蓄します。", "Dự trữ đầy đủ lương thực."),
        new("飲食店", "いんしょくてん", "Quán ăn, nhà hàng", "N2", "駅前に飲食店がたくさんあります。", "Trước ga có rất nhiều nhà hàng quán ăn."),

        new("飲む", "のむ", "Uống", "N5", "毎朝コーヒーを飲みます。", "Mỗi sáng tôi uống cà phê."),
        new("飲み物", "のみもの", "Đồ uống, thức uống", "N5", "冷たい飲み物を買いました。", "Tôi đã mua đồ uống lạnh."),
        new("飲料", "いんりょう", "Thức uống, nước giải khát", "N2", "自動販売機で飲料を買えます。", "Có thể mua đồ uống ở máy bán hàng tự động."),

        // ===== 手 / 口 / 家 / 友 / 父 / 母 / 交 / 作 / 便 / 内 / 予 / 品 (N5–N2) =====
        new("手", "て", "Tay", "N5", "食事の前に手を洗います。", "Rửa tay trước khi ăn."),
        new("手紙", "てがみ", "Bức thư", "N5", "母に手紙を書きました。", "Tôi đã viết thư cho mẹ."),
        new("相手", "あいて", "Đối phương, đối tác", "N3", "相手の気持ちを考えて話します。", "Nói chuyện có suy nghĩ đến cảm xúc đối phương."),
        new("手段", "しゅだん", "Phương tiện, biện pháp", "N2", "連絡手段を確認しておきます。", "Xác nhận trước phương thức liên lạc."),

        new("口", "くち", "Miệng; lối vào/ra", "N5", "駅の東口で待ち合わせます。", "Hẹn gặp ở cửa Đông nhà ga."),
        new("入口", "いりぐち", "Lối vào", "N5", "建物の入口に受付があります。", "Quầy lễ tân nằm ngay lối vào tòa nhà."),
        new("出口", "でぐち", "Lối ra", "N5", "出口は右側にあります。", "Lối ra ở bên phải."),
        new("口座", "こうざ", "Tài khoản ngân hàng", "N2", "銀行口座を開設しました。", "Tôi đã mở tài khoản ngân hàng."),

        new("家", "いえ", "Nhà, ngôi nhà", "N5", "駅から家まで歩いて10分です。", "Đi bộ từ ga về nhà mất 10 phút."),
        new("家族", "かぞく", "Gia đình", "N5", "家族は4人です。", "Gia đình tôi có 4 người."),
        new("家庭", "かてい", "Gia đình, tổ ấm", "N3", "仕事と家庭を両立させます。", "Cân bằng giữa công việc và gia đình."),
        new("専門家", "せんもんか", "Chuyên gia", "N2", "専門家にアドバイスを求めました。", "Tôi đã xin lời khuyên từ chuyên gia."),

        new("友達", "ともだち", "Bạn bè", "N5", "友達と日本語を練習します。", "Tôi luyện tiếng Nhật cùng bạn bè."),
        new("友人", "ゆうじん", "Bạn hữu (trang trọng)", "N3", "学生時代の友人と再会しました。", "Tôi gặp lại người bạn thời sinh viên."),
        new("友情", "ゆうじょう", "Tình bạn", "N3", "長い友情を大切にしています。", "Tôi trân trọng tình bạn lâu năm."),

        new("父", "ちち", "Bố (của mình)", "N5", "父は会社員です。", "Bố tôi là nhân viên văn phòng."),
        new("母", "はは", "Mẹ (của mình)", "N5", "母の料理が一番好きです。", "Tôi thích nhất món ăn mẹ nấu."),
        new("父母", "ふぼ", "Cha mẹ", "N3", "父母に感謝の気持ちを伝えました。", "Tôi đã bày tỏ lòng biết ơn với cha mẹ."),

        new("交通", "こうつう", "Giao thông", "N4", "ここは交通がとても便利です。", "Chỗ này giao thông rất thuận tiện."),
        new("交流", "こうりゅう", "Giao lưu", "N3", "留学生と交流するイベントに参加しました。", "Tôi đã tham gia sự kiện giao lưu với du học sinh."),
        new("交換", "こうかん", "Trao đổi, đổi lấy", "N3", "連絡先を交換しましょう。", "Chúng ta trao đổi thông tin liên lạc nhé."),
        new("交渉", "こうしょう", "Đàm phán, thương lượng", "N2", "取引先と条件を交渉します。", "Đàm phán điều kiện với đối tác."),

        new("作る", "つくる", "Làm, chế tạo, nấu", "N5", "毎日お弁当を作ります。", "Mỗi ngày tôi tự làm cơm hộp."),
        new("作文", "さくぶん", "Bài tập làm văn", "N5", "日本語で作文を書きました。", "Tôi đã viết một bài văn bằng tiếng Nhật."),
        new("作品", "さくひん", "Tác phẩm", "N3", "有名な画家の作品を鑑賞しました。", "Tôi đã thưởng thức tác phẩm của họa sĩ nổi tiếng."),
        new("作業", "さぎょう", "Công việc, thao tác", "N3", "チームで作業を分担します。", "Phân chia công việc trong nhóm."),
        new("作成", "さくせい", "Soạn thảo, lập (tài liệu)", "N2", "プレゼン資料を作成しています。", "Tôi đang soạn tài liệu thuyết trình."),

        new("便利", "べんり", "Tiện lợi", "N5", "このアプリはとても便利です。", "Ứng dụng này rất tiện lợi."),
        new("郵便", "ゆうびん", "Bưu điện, thư tín", "N4", "郵便局で荷物を送ります。", "Tôi gửi bưu phẩm ở bưu điện."),
        new("便り", "たより", "Tin tức, thư từ", "N2", "故郷からの便りが届きました。", "Thư từ quê nhà đã gửi đến."),

        new("案内", "あんない", "Hướng dẫn, chỉ dẫn", "N4", "係の人が席まで案内してくれました。", "Nhân viên đã hướng dẫn tôi đến chỗ ngồi."),
        new("内容", "ないよう", "Nội dung", "N3", "メールの内容を確認してください。", "Vui lòng kiểm tra nội dung email."),
        new("国内", "こくない", "Trong nước, nội địa", "N3", "国内旅行を計画しています。", "Tôi đang lên kế hoạch du lịch trong nước."),
        new("社内", "しゃない", "Nội bộ công ty", "N2", "社内で情報共有を行います。", "Thực hiện chia sẻ thông tin trong nội bộ công ty."),

        new("予定", "よてい", "Dự định, lịch trình", "N4", "週末の予定は決まりましたか。", "Bạn đã có dự định cuối tuần chưa?"),
        new("予約", "よやく", "Đặt trước, đặt chỗ", "N4", "レストランを予約しました。", "Tôi đã đặt bàn ở nhà hàng."),
        new("予算", "よさん", "Ngân sách, dự toán", "N3", "予算の範囲内で計画を立てます。", "Lập kế hoạch trong phạm vi ngân sách."),
        new("予測", "よそく", "Dự đoán, dự báo", "N2", "今後の需要を予測します。", "Dự báo nhu cầu trong thời gian tới."),

        new("品物", "しなもの", "Hàng hóa, đồ vật", "N4", "質の良い品物を選びます。", "Chọn những món hàng chất lượng tốt."),
        new("商品", "しょうひん", "Sản phẩm, mặt hàng", "N3", "新商品が来月発売されます。", "Sản phẩm mới sẽ ra mắt tháng sau."),
        new("品質", "ひんしつ", "Chất lượng sản phẩm", "N2", "品質管理を徹底しています。", "Quản lý chất lượng một cách triệt để."),

        // ===== Extra core Kanjis from the 35 unmapped & N5–N2 list =====
        new("体", "からだ", "Cơ thể", "N5", "体に気をつけてください。", "Hãy giữ gìn sức khỏe nhé."),
        new("体験", "たいけん", "Trải nghiệm", "N3", "日本文化を体験しました。", "Tôi đã trải nghiệm văn hóa Nhật Bản."),
        new("具体", "ぐたい", "Cụ thể", "N2", "具体的な例を挙げて説明します。", "Tôi sẽ đưa ra ví dụ cụ thể để giải thích."),

        new("地図", "ちず", "Bản đồ", "N5", "地図を見て道を探します。", "Xem bản đồ để tìm đường."),
        new("地域", "ちいき", "Khu vực, địa phương", "N3", "地域のボランティアに参加します。", "Tham gia tình nguyện tại địa phương."),
        new("地位", "ちい", "Địa vị, vị thế", "N2", "社会的な地位を築きました。", "Xây dựng vị thế xã hội."),

        new("待つ", "まつ", "Đợi, chờ", "N5", "駅で10分待ちました。", "Tôi đã đợi 10 phút ở nhà ga."),
        new("期待", "きたい", "Kỳ vọng, mong đợi", "N3", "あなたの活躍を期待しています。", "Tôi rất kỳ vọng vào thành công của bạn."),
        new("招待", "しょうたい", "Mời (dự tiệc/sự kiện)", "N3", "友達を結婚式に招待しました。", "Tôi đã mời bạn bè đến lễ cưới."),

        new("持つ", "もつ", "Cầm, mang, sở hữu", "N5", "傘を持って出かけます。", "Tôi mang theo ô khi ra ngoài."),
        new("気持ち", "きもち", "Cảm xúc, tâm trạng", "N4", "嬉しい気持ちを伝えました。", "Tôi đã bày tỏ cảm xúc vui mừng."),
        new("維持", "いじ", "Duy trì", "N2", "高いモチベーションを維持します。", "Duy trì động lực học tập cao."),

        new("近い", "ちかい", "Gần", "N5", "家から学校まで近いです。", "Từ nhà đến trường rất gần."),
        new("最近", "さいきん", "Gần đây", "N4", "最近よく運動しています。", "Gần đây tôi hay tập thể dục."),
        new("身近", "みぢか", "Gần gũi, quen thuộc", "N2", "身近なテーマで作文を書きます。", "Viết bài văn về chủ đề gần gũi."),

        new("後ろ", "うしろ", "Phía sau", "N5", "駅の後ろに公園があります。", "Phía sau nhà ga có công viên."),
        new("午後", "ごご", "Buổi chiều", "N5", "午後から雨が降るそうです。", "Nghe nói từ chiều sẽ có mưa."),
        new("最後", "さいご", "Cuối cùng", "N4", "最後まで諦めずに頑張ります。", "Tôi sẽ cố gắng đến cùng không bỏ cuộc."),
        new("後悔", "こうかい", "Hối hận", "N3", "後悔しないように準備します。", "Chuẩn bị kỹ để không phải hối hận."),

        new("朝", "あさ", "Buổi sáng", "N5", "毎朝6時に起きます。", "Mỗi sáng tôi dậy lúc 6 giờ."),
        new("朝食", "ちょうしょく", "Bữa sáng", "N3", "ホテルで朝食をとりました。", "Tôi đã ăn sáng ở khách sạn."),

        new("電車", "でんしゃ", "Tàu điện", "N5", "毎日電車で通勤しています。", "Mỗi ngày tôi đi làm bằng tàu điện."),
        new("電気", "でんき", "Điện, đèn điện", "N5", "部屋の電気をつけてください。", "Hãy bật đèn phòng lên."),
        new("電子", "でんし", "Điện tử", "N3", "電子辞書を使っています。", "Tôi đang dùng từ điển điện tử."),

        new("車", "くるま", "Xe ô tô", "N5", "車で海へ行きました。", "Tôi đã đi biển bằng ô tô."),
        new("自転車", "じてんしゃ", "Xe đạp", "N5", "自転車で通学しています。", "Tôi đi học bằng xe đạp."),
        new("駐車", "ちゅうしゃ", "Đỗ xe, đậu xe", "N3", "ここに駐車してはいけません。", "Không được đỗ xe ở đây."),

        new("試験", "しけん", "Kỳ thi, bài kiểm tra", "N4", "来月JLPTの試験があります。", "Tháng sau có kỳ thi JLPT."),
        new("経験", "けいけん", "Kinh nghiệm", "N4", "いい経験になりました。", "Đó là một kinh nghiệm quý báu."),
        new("実験", "じっけん", "Thí nghiệm", "N3", "大学の研究室で実験をしています。", "Tôi đang làm thí nghiệm ở phòng lab đại học."),

        new("部屋", "へや", "Căn phòng", "N5", "私の部屋は2階にあります。", "Phòng tôi ở tầng 2."),
        new("全部", "ぜんぶ", "Toàn bộ, tất cả", "N5", "宿題を全部終わらせました。", "Tôi đã làm xong toàn bộ bài tập."),
        new("部分", "ぶぶん", "Một phần, bộ phận", "N3", "間違えた部分を復習します。", "Ôn lại những phần đã làm sai."),
        new("部長", "ぶちょう", "Trưởng phòng", "N4", "部長に報告書を提出しました。", "Tôi đã nộp báo cáo cho trưởng phòng."),

        new("最初", "さいしょ", "Đầu tiên, ban đầu", "N4", "最初は難しかったですが慣れました。", "Ban đầu hơi khó nhưng tôi đã quen."),
        new("初級", "しょきゅう", "Sơ cấp", "N3", "初級クラスから始めました。", "Tôi bắt đầu từ lớp sơ cấp."),
        new("初心者", "しょしんしゃ", "Người mới bắt đầu", "N3", "初心者にも分かりやすい教材です。", "Giáo trình dễ hiểu cho cả người mới bắt đầu."),

        new("結果", "けっか", "Kết quả", "N3", "テストの結果が発表されました。", "Kết quả bài kiểm tra đã được công bố."),
        new("結婚", "けっこん", "Kết hôn", "N5", "姉は来年結婚します。", "Chị gái tôi sẽ kết hôn vào năm sau."),
        new("結論", "けつろん", "Kết luận", "N2", "話し合いの末に結論が出ました。", "Sau khi thảo luận đã đi đến kết luận."),

        new("報告", "ほうこく", "Báo cáo", "N3", "進捗を上司に報告します。", "Báo cáo tiến độ cho cấp trên."),
        new("情報", "じょうほう", "Thông tin", "N3", "正確な情報を集めます。", "Thu thập thông tin chính xác."),
        new("予報", "よほう", "Dự báo", "N4", "天気予報を確認しました。", "Tôi đã xem dự báo thời tiết."),
        new("提案", "ていあん", "Đề xuất, đề nghị", "N3", "改善案を提案しました。", "Tôi đã đề xuất phương án cải thiện."),
        new("提出", "ていしゅつ", "Nộp (bài/hồ sơ)", "N3", "レポートを期限内に提出します。", "Nộp báo cáo đúng thời hạn."),
        new("改善", "かいぜん", "Cải thiện, cải tiến", "N2", "弱点を少しずつ改善します。", "Cải thiện dần các điểm yếu."),
        new("評価", "ひょうか", "Đánh giá", "N3", "高い評価をいただきました。", "Tôi đã nhận được đánh giá cao."),
        new("議論", "ぎろん", "Thảo luận, tranh luận", "N3", "チームで活発に議論しました。", "Cả nhóm đã thảo luận sôi nổi."),
        new("適切", "てきせつ", "Thích hợp, phù hợp", "N2", "場面に合った適切な表現を選びます。", "Chọn cách diễn đạt phù hợp với tình huống."),
        new("印刷", "いんさつ", "In ấn", "N3", "資料を10部印刷してください。", "Vui lòng in 10 bản tài liệu."),
        new("印象", "いんしょう", "Ấn tượng", "N3", "第一印象はとても大切です。", "Ấn tượng đầu tiên rất quan trọng."),
        new("延期", "えんき", "Hoãn lại", "N3", "イベントは来週に延期されました。", "Sự kiện đã được hoãn sang tuần sau."),
        new("研修", "けんしゅう", "Đào tạo, tập huấn", "N2", "新入社員研修に参加しました。", "Tôi đã tham gia khóa đào tạo nhân viên mới."),
        new("手帳", "てちょう", "Sổ tay kế hoạch", "N3", "予定を手帳に書き込みます。", "Ghi lịch trình vào sổ tay."),
        new("貸す", "かす", "Cho mượn", "N5", "友達に傘を貸しました。", "Tôi đã cho bạn mượn ô."),
        new("出演", "しゅつえん", "Biểu diễn, tham gia diễn xuất", "N2", "テレビ番組に出演しました。", "Tham gia xuất hiện trên chương trình truyền hình."),
    ];

    public async Task<SeedResult> SeedAsync(CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            if (!await IsSchemaReadyAsync(ct))
            {
                logger.LogWarning("Database schema is not ready for KanjiMultiLevelVocabularySeeder; skipping.");
                return new SeedResult(false, 0, 0, 0);
            }

            // Load all active CertificateLevels across JLPT, Kanken, JSST (and any admin-configured certificates)
            var allCertificateLevels = await db.CertificateLevels
                .Include(l => l.CertificateType)
                .Where(l => !l.IsDeleted && l.CertificateType != null && !l.CertificateType.IsDeleted)
                .ToListAsync(ct);

            var levelByCode = allCertificateLevels
                .Where(l => !string.IsNullOrWhiteSpace(l.Code))
                .GroupBy(l => l.Code.Trim().ToUpperInvariant())
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(x => x.CertificateType?.SortOrder ?? 99).ThenBy(x => x.Id).First(),
                    StringComparer.OrdinalIgnoreCase);

            var levelCodeById = allCertificateLevels
                .Where(l => !string.IsNullOrWhiteSpace(l.Code))
                .ToDictionary(l => l.Id, l => l.Code.Trim());

            if (levelByCode.Count == 0)
            {
                logger.LogWarning("No CertificateLevels found for KanjiMultiLevelVocabularySeeder; skipping.");
                return new SeedResult(true, 0, 0, 0);
            }

            var validLevelIds = allCertificateLevels.Select(l => l.Id).ToHashSet();

            // 1. Seed missing multi-level vocabularies & their ContentLevelMappings (JLPT + Kanken + JSST)
            var existingVocabs = await db.Vocabularies
                .Where(v => !v.IsDeleted)
                .Include(v => v.ContentLevelMappings!.Where(m => !m.IsDeleted))
                .ToListAsync(ct);

            var vocabByWord = existingVocabs
                .GroupBy(v => v.Word.Trim(), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var vocabsAdded = 0;
            var vocabMappingsAdded = 0;
            var now = DateTime.UtcNow;

            foreach (var seed in MultiLevelVocabularies)
            {
                if (!levelByCode.TryGetValue(seed.LevelCode, out var jlptLevel))
                    continue;

                if (!vocabByWord.TryGetValue(seed.Word, out var vocab))
                {
                    vocab = new Vocabulary
                    {
                        Word = seed.Word,
                        Reading = seed.Reading,
                        Meaning = seed.Meaning,
                        ExampleSentence = seed.ExampleSentence,
                        ExampleSentenceMeaning = seed.ExampleMeaning,
                        Status = ContentStatus.Published,
                        Version = 1,
                        CreatedDate = now,
                        ContentLevelMappings = [],
                    };
                    db.Vocabularies.Add(vocab);
                    vocabByWord[seed.Word] = vocab;
                    existingVocabs.Add(vocab);
                    vocabsAdded++;
                }

                vocab.ContentLevelMappings ??= [];
                var existingVocabLevelIds = vocab.ContentLevelMappings
                    .Where(m => !m.IsDeleted)
                    .Select(m => m.CertificateLevelId)
                    .ToHashSet();

                // Map JLPT + equivalent Kanken & JSST levels for this vocabulary word
                var singleKanji = seed.Word.Length == 1 ? seed.Word : null;
                var targetCodes = new List<string> { seed.LevelCode };
                targetCodes.AddRange(GetEquivalentCertificateLevelCodes(seed.LevelCode, singleKanji));

                foreach (var targetCode in targetCodes)
                {
                    if (!levelByCode.TryGetValue(targetCode, out var targetLevel)) continue;
                    if (existingVocabLevelIds.Contains(targetLevel.Id)) continue;
                    vocab.ContentLevelMappings.Add(new ContentLevelMapping
                    {
                        CertificateLevelId = targetLevel.Id,
                        Vocabulary = vocab,
                        CreatedDate = now,
                    });
                    existingVocabLevelIds.Add(targetLevel.Id);
                    vocabMappingsAdded++;
                }
            }

            // Also ensure all pre-existing published vocabularies with JLPT levels get equivalent Kanken & JSST mappings
            foreach (var vocab in existingVocabs.Where(v => v.Status == ContentStatus.Published))
            {
                vocab.ContentLevelMappings ??= [];
                var existingIds = vocab.ContentLevelMappings
                    .Where(m => !m.IsDeleted)
                    .Select(m => m.CertificateLevelId)
                    .ToHashSet();
                var existingJlptCodes = existingIds
                    .Where(id => levelCodeById.TryGetValue(id, out var code) && code.Length == 2 && code[0] is 'N' or 'n')
                    .Select(id => levelCodeById[id].ToUpperInvariant())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var singleKanji = vocab.Word?.Length == 1 ? vocab.Word : null;
                foreach (var jlptCode in existingJlptCodes)
                {
                    foreach (var equivCode in GetEquivalentCertificateLevelCodes(jlptCode, singleKanji))
                    {
                        if (!levelByCode.TryGetValue(equivCode, out var equivLevel)) continue;
                        if (existingIds.Contains(equivLevel.Id)) continue;
                        vocab.ContentLevelMappings.Add(new ContentLevelMapping
                        {
                            CertificateLevelId = equivLevel.Id,
                            VocabularyId = vocab.Id > 0 ? vocab.Id : null,
                            Vocabulary = vocab.Id > 0 ? null : vocab,
                            CreatedDate = now,
                        });
                        existingIds.Add(equivLevel.Id);
                        vocabMappingsAdded++;
                    }
                }
            }

            if (vocabsAdded > 0 || vocabMappingsAdded > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            // 2. Load all published Kanjis and their active ContentLevelMappings
            var kanjis = await db.Kanjis
                .Where(k => !k.IsDeleted && k.Status == ContentStatus.Published)
                .Include(k => k.ContentLevelMappings!.Where(m => !m.IsDeleted))
                .ToListAsync(ct);

            // Build lookup: Kanji character -> all CertificateLevelIds (JLPT, Kanken, JSST) from published Vocabularies containing that char
            var publishedVocabLevels = await db.Vocabularies
                .AsNoTracking()
                .Where(v => !v.IsDeleted && v.Status == ContentStatus.Published)
                .Select(v => new
                {
                    v.Word,
                    LevelIds = v.ContentLevelMappings!
                        .Where(m => !m.IsDeleted && validLevelIds.Contains(m.CertificateLevelId))
                        .Select(m => m.CertificateLevelId)
                        .ToList(),
                })
                .ToListAsync(ct);

            var levelIdsByKanjiChar = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            foreach (var v in publishedVocabLevels)
            {
                if (string.IsNullOrEmpty(v.Word) || v.LevelIds.Count == 0) continue;
                foreach (var ch in v.Word)
                {
                    if (!IsCjkUnifiedIdeograph(ch)) continue;
                    var key = ch.ToString();
                    if (!levelIdsByKanjiChar.TryGetValue(key, out var set))
                    {
                        set = [];
                        levelIdsByKanjiChar[key] = set;
                    }
                    foreach (var levelId in v.LevelIds)
                    {
                        set.Add(levelId);
                    }
                }
            }

            var kanjiMappingsAdded = 0;

            foreach (var kanji in kanjis)
            {
                var ch = (kanji.Character ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(ch)) continue;

                var existingLevelIds = (kanji.ContentLevelMappings ?? [])
                    .Where(m => !m.IsDeleted)
                    .Select(m => m.CertificateLevelId)
                    .ToHashSet();

                var desiredLevelIds = new HashSet<int>();

                // Add fallback primary level(s) for Kanjis that previously had no level at all
                if (FallbackKanjiLevels.TryGetValue(ch, out var fallbackCodes))
                {
                    foreach (var code in fallbackCodes)
                    {
                        if (levelByCode.TryGetValue(code, out var lvl))
                            desiredLevelIds.Add(lvl.Id);
                    }
                }

                // Add authentic Kanken Grade 1 / Grade 2 base levels directly
                if (Kanken10KyuChars.Contains(ch) && levelByCode.TryGetValue("10-kyu", out var k10))
                    desiredLevelIds.Add(k10.Id);
                if (Kanken9KyuChars.Contains(ch) && levelByCode.TryGetValue("9-kyu", out var k9))
                    desiredLevelIds.Add(k9.Id);

                // Add every CertificateLevel (JLPT, Kanken, JSST) represented by published Vocabularies containing this Kanji
                if (levelIdsByKanjiChar.TryGetValue(ch, out var vocabLevelSet))
                {
                    foreach (var levelId in vocabLevelSet)
                    {
                        desiredLevelIds.Add(levelId);
                    }
                }

                // Derive equivalent Kanken & JSST levels from every JLPT level on this Kanji (existing or newly added)
                var allJlptCodesForKanji = existingLevelIds.Concat(desiredLevelIds)
                    .Where(id => levelCodeById.TryGetValue(id, out var code) && code.Length == 2 && code[0] is 'N' or 'n')
                    .Select(id => levelCodeById[id].ToUpperInvariant())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var jlptCode in allJlptCodesForKanji)
                {
                    foreach (var equivCode in GetEquivalentCertificateLevelCodes(jlptCode, ch))
                    {
                        if (levelByCode.TryGetValue(equivCode, out var equivLevel))
                            desiredLevelIds.Add(equivLevel.Id);
                    }
                }

                foreach (var levelId in desiredLevelIds)
                {
                    if (existingLevelIds.Contains(levelId)) continue;
                    db.ContentLevelMappings.Add(new ContentLevelMapping
                    {
                        CertificateLevelId = levelId,
                        KanjiId = kanji.Id,
                        CreatedDate = now,
                    });
                    existingLevelIds.Add(levelId);
                    kanjiMappingsAdded++;
                }
            }

            if (kanjiMappingsAdded > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            if (vocabsAdded > 0 || vocabMappingsAdded > 0 || kanjiMappingsAdded > 0)
            {
                logger.LogInformation(
                    "KanjiMultiLevelVocabularySeeder applied: {Vocabs} vocabularies, {VocabMappings} vocab level mappings, {KanjiMappings} kanji level mappings.",
                    vocabsAdded, vocabMappingsAdded, kanjiMappingsAdded);
            }

            return new SeedResult(true, vocabsAdded, vocabMappingsAdded, kanjiMappingsAdded);
        });
    }

    private static bool IsCjkUnifiedIdeograph(char ch)
        => (ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF');

    private async Task<bool> IsSchemaReadyAsync(CancellationToken ct)
    {
        try
        {
            _ = await db.CertificateLevels.AsNoTracking().AnyAsync(ct);
            _ = await db.Kanjis.AsNoTracking().AnyAsync(ct);
            _ = await db.Vocabularies.AsNoTracking().AnyAsync(ct);
            _ = await db.ContentLevelMappings.AsNoTracking().AnyAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
