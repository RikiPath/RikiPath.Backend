using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RikiPath.Application.Handlers;
using RikiPath.Application.Helpers;
using RikiPath.Application.IServices;
using RikiPath.Application.Responses;
using RikiPath.Application.Responses.Content;
using RikiPath.Application.Services.ContentAuthoring;
using RikiPath.Domain.Entities;
using RikiPath.Domain.Enums;

namespace RikiPath.Application.Services;

public sealed record ContentBankEntry(int Id, ImportEntityType EntityType, string NaturalKey,
    int? TargetEntityId, ContentApprovalStatus Status, Guid? LatestBatchId, DateTime? UpdatedAt);

public sealed class ManualContentService(IUnitOfWork uow, IClaimService claims, IContentApprovalNotifierService? notifier = null,
    IContentAudioTranscriptionService? audioTranscriptions = null, ISidebarCounterNotifier? sidebarNotifier = null)
{
    private const string ManualSource = "Nhập tay";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public async Task<ApiResponse<UnifiedAuthorContentSearchResponse>> SearchUnifiedAsync(
        ImportEntityType type,
        UnifiedAuthorContentSearchRequest filter,
        CancellationToken ct)
    {
        if (type is not (ImportEntityType.Vocabulary or ImportEntityType.Kanji or ImportEntityType.Grammar or ImportEntityType.Lesson))
            return ApiResponse<UnifiedAuthorContentSearchResponse>.Fail("Loại học liệu không hỗ trợ danh sách hợp nhất.");

        var userId = claims.GetUserClaim().Id;
        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var levels = await uow.CertificateLevels.Query().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.Code })
            .ToDictionaryAsync(x => x.Id, x => x.Code, ct);

        var skills = await uow.LanguageSkills.Query().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var myRequests = await uow.ContentApprovalRequests.Query().AsNoTracking()
            .Where(r => !r.IsDeleted && r.SubmittedByUserId == userId && r.EntityType == type
                && r.Status != ContentApprovalStatus.Unpublished)
            .OrderByDescending(r => r.ModifiedDate ?? r.CreatedDate ?? r.SubmittedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        var ownedEntityIds = (await uow.ContentBankItems.Query().AsNoTracking()
            .Where(b => !b.IsDeleted && b.OwnerUserId == userId && b.EntityType == type && b.TargetEntityId.HasValue)
            .Select(b => b.TargetEntityId!.Value)
            .ToListAsync(ct)).ToHashSet();

        foreach (var req in myRequests)
        {
            if (req.Status == ContentApprovalStatus.Approved && req.TargetEntityId is > 0)
                ownedEntityIds.Add(req.TargetEntityId.Value);
        }

        var legacyApprovedKeys = myRequests
            .Where(r => r.Status == ContentApprovalStatus.Approved && !r.TargetEntityId.HasValue && !string.IsNullOrWhiteSpace(r.RowKey))
            .Select(r => r.RowKey.Trim())
            .ToHashSet(StringComparer.Ordinal);

        var proposalByEntityId = new Dictionary<int, ContentApprovalRequest>();
        var unlinkedActiveRequests = new List<ContentApprovalRequest>();

        var rows = new List<(UnifiedAuthorContentItem Item, IReadOnlyCollection<int> LevelIds)>();

        async Task PopulateEntitiesAsync()
        {
            var liveEntityIds = new HashSet<int>();

            if (type == ImportEntityType.Vocabulary)
            {
                var entities = await uow.Vocabularies.Query().AsNoTracking()
                    .Where(v => !v.IsDeleted && v.Status == ContentStatus.Published)
                    .Select(v => new
                    {
                        v.Id,
                        v.Word,
                        v.Reading,
                        v.Meaning,
                        v.ExampleSentence,
                        v.ExampleSentenceMeaning,
                        v.AudioUrl,
                        UpdatedAt = v.ModifiedDate ?? v.CreatedDate,
                        Levels = v.ContentLevelMappings!
                            .Where(m => !m.IsDeleted && m.CertificateLevel != null && !m.CertificateLevel.IsDeleted)
                            .OrderBy(m => m.CertificateLevel.SortOrder)
                            .ThenBy(m => m.CertificateLevelId)
                            .Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code })
                            .ToList(),
                    })
                    .ToListAsync(ct);

                foreach (var e in entities) liveEntityIds.Add(e.Id);
                PartitionRequests(myRequests, liveEntityIds, proposalByEntityId, unlinkedActiveRequests);

                foreach (var e in entities)
                {
                    var key = $"{e.Word.Trim()} / {e.Reading.Trim()}";
                    var isMine = ownedEntityIds.Contains(e.Id) || legacyApprovedKeys.Contains(key);
                    proposalByEntityId.TryGetValue(e.Id, out var proposal);
                    var levelIds = e.Levels.Select(l => l.CertificateLevelId).ToArray();
                    var dto = new UnifiedAuthorContentItem
                    {
                        CanonicalId = $"entity:{e.Id}",
                        SourceKind = "Entity",
                        EntityId = e.Id,
                        Status = "Approved",
                        IsMine = isMine,
                        CertificateLevelId = levelIds.FirstOrDefault(),
                        JlptLevelName = string.Join(", ", e.Levels.Select(l => l.Code)),
                        Word = e.Word,
                        Reading = e.Reading,
                        Meaning = e.Meaning,
                        ExampleSentence = e.ExampleSentence,
                        ExampleSentenceMeaning = e.ExampleSentenceMeaning,
                        AudioUrl = e.AudioUrl,
                        UpdatedAt = e.UpdatedAt,
                    };
                    AttachProposal(dto, proposal);
                    rows.Add((dto, levelIds));
                }
            }
            else if (type == ImportEntityType.Kanji)
            {
                var entities = await uow.Kanjis.Query().AsNoTracking()
                    .Where(k => !k.IsDeleted && k.Status == ContentStatus.Published)
                    .Select(k => new
                    {
                        k.Id,
                        k.Character,
                        k.Meaning,
                        k.SinoVietnamese,
                        k.OnYomi,
                        k.KunYomi,
                        k.StrokeCount,
                        k.StrokeOrderImageUrl,
                        k.AudioUrl,
                        UpdatedAt = k.ModifiedDate ?? k.CreatedDate,
                        Levels = k.ContentLevelMappings!
                            .Where(m => !m.IsDeleted && m.CertificateLevel != null && !m.CertificateLevel.IsDeleted)
                            .OrderBy(m => m.CertificateLevel.SortOrder)
                            .ThenBy(m => m.CertificateLevelId)
                            .Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code })
                            .ToList(),
                    })
                    .ToListAsync(ct);

                foreach (var e in entities) liveEntityIds.Add(e.Id);
                PartitionRequests(myRequests, liveEntityIds, proposalByEntityId, unlinkedActiveRequests);

                foreach (var e in entities)
                {
                    var key = e.Character.Trim();
                    var isMine = ownedEntityIds.Contains(e.Id) || legacyApprovedKeys.Contains(key);
                    proposalByEntityId.TryGetValue(e.Id, out var proposal);
                    var levelIds = e.Levels.Select(l => l.CertificateLevelId).ToArray();
                    var dto = new UnifiedAuthorContentItem
                    {
                        CanonicalId = $"entity:{e.Id}",
                        SourceKind = "Entity",
                        EntityId = e.Id,
                        Status = "Approved",
                        IsMine = isMine,
                        CertificateLevelId = levelIds.FirstOrDefault(),
                        JlptLevelName = string.Join(", ", e.Levels.Select(l => l.Code)),
                        Character = e.Character,
                        Meaning = e.Meaning,
                        SinoVietnamese = e.SinoVietnamese,
                        OnYomi = e.OnYomi,
                        KunYomi = e.KunYomi,
                        StrokeCount = e.StrokeCount,
                        StrokeOrderUrl = e.StrokeOrderImageUrl,
                        AudioUrl = e.AudioUrl,
                        UpdatedAt = e.UpdatedAt,
                    };
                    AttachProposal(dto, proposal);
                    rows.Add((dto, levelIds));
                }
            }
            else if (type == ImportEntityType.Grammar)
            {
                var entities = await uow.GrammarPatterns.Query().AsNoTracking()
                    .Where(g => !g.IsDeleted && g.Status == ContentStatus.Published)
                    .Select(g => new
                    {
                        g.Id,
                        g.Title,
                        g.Structure,
                        g.UsageNotes,
                        g.ExampleSentence,
                        g.ExampleSentenceMeaning,
                        UpdatedAt = g.ModifiedDate ?? g.CreatedDate,
                        Levels = g.ContentLevelMappings!
                            .Where(m => !m.IsDeleted && m.CertificateLevel != null && !m.CertificateLevel.IsDeleted)
                            .OrderBy(m => m.CertificateLevel.SortOrder)
                            .ThenBy(m => m.CertificateLevelId)
                            .Select(m => new { m.CertificateLevelId, m.CertificateLevel.Code })
                            .ToList(),
                    })
                    .ToListAsync(ct);

                foreach (var e in entities) liveEntityIds.Add(e.Id);
                PartitionRequests(myRequests, liveEntityIds, proposalByEntityId, unlinkedActiveRequests);

                foreach (var e in entities)
                {
                    var key = e.Title.Trim();
                    var isMine = ownedEntityIds.Contains(e.Id) || legacyApprovedKeys.Contains(key);
                    proposalByEntityId.TryGetValue(e.Id, out var proposal);
                    var levelIds = e.Levels.Select(l => l.CertificateLevelId).ToArray();
                    var dto = new UnifiedAuthorContentItem
                    {
                        CanonicalId = $"entity:{e.Id}",
                        SourceKind = "Entity",
                        EntityId = e.Id,
                        Status = "Approved",
                        IsMine = isMine,
                        CertificateLevelId = levelIds.FirstOrDefault(),
                        JlptLevelName = string.Join(", ", e.Levels.Select(l => l.Code)),
                        Title = e.Title,
                        Structure = e.Structure,
                        Explanation = e.UsageNotes,
                        ExampleSentence = e.ExampleSentence,
                        ExampleSentenceMeaning = e.ExampleSentenceMeaning,
                        UpdatedAt = e.UpdatedAt,
                    };
                    AttachProposal(dto, proposal);
                    rows.Add((dto, levelIds));
                }
            }
            else
            {
                var entities = await uow.Lessons.Query().AsNoTracking()
                    .Where(l => !l.IsDeleted && l.Status == ContentStatus.Published)
                    .Select(l => new
                    {
                        l.Id,
                        l.Title,
                        l.Description,
                        l.AudioUrl,
                        l.SortOrder,
                        l.EstimatedMinutes,
                        l.CertificateLevelId,
                        LevelCode = l.CertificateLevel.Code,
                        l.LanguageSkillId,
                        SkillName = l.LanguageSkill.Name,
                        TopicTitle = l.Topic != null && !l.Topic.IsDeleted ? l.Topic.Title : null,
                        UpdatedAt = l.ModifiedDate ?? l.CreatedDate,
                        VocabCount = l.LessonVocabularies != null ? l.LessonVocabularies.Count : 0,
                        KanjiCount = l.LessonKanjis != null ? l.LessonKanjis.Count : 0,
                        GrammarCount = l.LessonGrammars != null ? l.LessonGrammars.Count : 0,
                    })
                    .ToListAsync(ct);

                foreach (var e in entities) liveEntityIds.Add(e.Id);
                PartitionRequests(myRequests, liveEntityIds, proposalByEntityId, unlinkedActiveRequests);

                foreach (var e in entities)
                {
                    var key = $"{e.Title.Trim()} / {e.LevelCode?.Trim() ?? "Không cấp độ"}";
                    var isMine = ownedEntityIds.Contains(e.Id) || legacyApprovedKeys.Contains(key);
                    proposalByEntityId.TryGetValue(e.Id, out var proposal);
                    var dto = new UnifiedAuthorContentItem
                    {
                        CanonicalId = $"entity:{e.Id}",
                        SourceKind = "Entity",
                        EntityId = e.Id,
                        Status = "Approved",
                        IsMine = isMine,
                        CertificateLevelId = e.CertificateLevelId,
                        JlptLevelName = e.LevelCode ?? string.Empty,
                        LanguageSkillId = e.LanguageSkillId,
                        SkillName = e.SkillName,
                        Title = e.Title,
                        Description = e.Description,
                        AudioUrl = e.AudioUrl,
                        TopicTitle = e.TopicTitle,
                        SortOrder = e.SortOrder,
                        EstimatedMinutes = e.EstimatedMinutes,
                        VocabularyCount = e.VocabCount,
                        KanjiCount = e.KanjiCount,
                        GrammarCount = e.GrammarCount,
                        UpdatedAt = e.UpdatedAt,
                    };
                    AttachProposal(dto, proposal);
                    rows.Add((dto, e.CertificateLevelId is int levelId ? [levelId] : Array.Empty<int>()));
                }
            }
        }

        await PopulateEntitiesAsync();

        foreach (var req in unlinkedActiveRequests)
        {
            var reqItem = BuildRequestRow(type, req, levels, skills);
            var levelIds = reqItem.CertificateLevelId is > 0 ? [reqItem.CertificateLevelId.Value] : Array.Empty<int>();
            rows.Add((reqItem, levelIds));
        }

        var hasLegacyDrafts = rows.Any(r =>
            r.Item.Status == "Draft" || r.Item.PendingProposalStatus == "Draft");
        var unfilteredTotal = rows.Count;

        IEnumerable<(UnifiedAuthorContentItem Item, IReadOnlyCollection<int> LevelIds)> filtered = rows;

        if (string.Equals(filter.Scope, "mine", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(r => r.Item.IsMine || r.Item.SourceKind == "Request" || r.Item.HasPendingProposal);
        }

        var normalizedStatusFilter = NormalizeUnifiedStatusFilter(filter.Status);
        if (!string.IsNullOrEmpty(normalizedStatusFilter))
        {
            filtered = normalizedStatusFilter switch
            {
                "Approved" => filtered.Where(r => r.Item.Status == "Approved"),
                "PendingReview" => filtered.Where(r => r.Item.Status == "PendingReview" || r.Item.PendingProposalStatus == "PendingReview"),
                "ChangesRequested" => filtered.Where(r => r.Item.Status == "ChangesRequested" || r.Item.PendingProposalStatus == "ChangesRequested"),
                "Draft" => filtered.Where(r => r.Item.Status == "Draft" || r.Item.PendingProposalStatus == "Draft"),
                _ => filtered,
            };
        }

        if (filter.JlptLevelId is > 0)
        {
            var lvlId = filter.JlptLevelId.Value;
            filtered = filtered.Where(r => r.LevelIds.Contains(lvlId));
        }

        if (filter.SkillId is > 0)
        {
            var skillId = filter.SkillId.Value;
            filtered = filtered.Where(r => r.Item.LanguageSkillId == skillId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var term = filter.Keyword.Trim();
            filtered = filtered.Where(r => MatchesKeyword(r.Item, term));
        }

        var sortKey = (filter.SortBy ?? (type == ImportEntityType.Lesson ? "order" : "recent")).Trim().ToLowerInvariant();
        var sorted = sortKey switch
        {
            "name" => filtered
                .OrderBy(r => PrimarySortText(type, r.Item), StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true))
                .ThenBy(r => r.Item.EntityId ?? r.Item.ApprovalRequestId ?? 0),
            "oldest" => filtered
                .OrderBy(r => r.Item.UpdatedAt ?? DateTime.MinValue)
                .ThenBy(r => r.Item.EntityId ?? r.Item.ApprovalRequestId ?? 0),
            "order" when type == ImportEntityType.Lesson => filtered
                .OrderBy(r => r.Item.CertificateLevelId ?? int.MaxValue)
                .ThenBy(r => r.Item.SortOrder ?? int.MaxValue)
                .ThenBy(r => r.Item.Title ?? string.Empty, StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true)),
            _ => filtered
                .OrderByDescending(r => r.Item.HasPendingProposal || r.Item.SourceKind == "Request" ? 1 : 0)
                .ThenByDescending(r => r.Item.UpdatedAt ?? DateTime.MinValue)
                .ThenByDescending(r => r.Item.ApprovalRequestId ?? r.Item.EntityId ?? 0),
        };

        var materialized = sorted.Select(r => r.Item).ToList();
        var total = materialized.Count;
        var paged = materialized.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return ApiResponse<UnifiedAuthorContentSearchResponse>.Success(new UnifiedAuthorContentSearchResponse
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
            UnfilteredTotalCount = unfilteredTotal,
            HasLegacyDrafts = hasLegacyDrafts,
            Items = paged,
        });
    }

    private static void PartitionRequests(
        List<ContentApprovalRequest> myRequests,
        HashSet<int> liveEntityIds,
        Dictionary<int, ContentApprovalRequest> proposalByEntityId,
        List<ContentApprovalRequest> unlinkedActiveRequests)
    {
        foreach (var req in myRequests)
        {
            if (req.Status == ContentApprovalStatus.Approved) continue;
            if (req.TargetEntityId is int targetId && liveEntityIds.Contains(targetId))
            {
                proposalByEntityId.TryAdd(targetId, req);
            }
            else
            {
                unlinkedActiveRequests.Add(req);
            }
        }
    }

    private static void AttachProposal(UnifiedAuthorContentItem dto, ContentApprovalRequest? proposal)
    {
        if (proposal is null) return;
        dto.HasPendingProposal = true;
        dto.PendingProposalId = proposal.Id;
        dto.PendingProposalStatus = NormalizeAuthorStatus(proposal.Status);
        dto.ReviewNote = proposal.ReviewNote;
        dto.ReviewedByName = proposal.ReviewedByName;
        dto.ReviewedAt = proposal.ReviewedAt;
        dto.HasReviewFeedback = !string.IsNullOrWhiteSpace(proposal.ReviewNote);
        var proposalAt = proposal.ModifiedDate ?? proposal.CreatedDate ?? proposal.SubmittedAt;
        if (!dto.UpdatedAt.HasValue || proposalAt > dto.UpdatedAt.Value)
            dto.UpdatedAt = proposalAt;
    }

    private static UnifiedAuthorContentItem BuildRequestRow(
        ImportEntityType type,
        ContentApprovalRequest req,
        IReadOnlyDictionary<int, string> levels,
        IReadOnlyDictionary<int, string> skills)
    {
        var item = new UnifiedAuthorContentItem
        {
            CanonicalId = $"request:{req.Id}",
            SourceKind = "Request",
            EntityId = req.TargetEntityId,
            ApprovalRequestId = req.Id,
            Status = NormalizeAuthorStatus(req.Status),
            IsMine = true,
            ReviewNote = req.ReviewNote,
            ReviewedByName = req.ReviewedByName,
            ReviewedAt = req.ReviewedAt,
            HasReviewFeedback = !string.IsNullOrWhiteSpace(req.ReviewNote),
            UpdatedAt = req.ModifiedDate ?? req.CreatedDate ?? req.SubmittedAt,
        };

        try
        {
            if (type == ImportEntityType.Vocabulary)
            {
                var p = JsonSerializer.Deserialize<VocabularyImportPayloadResponse>(req.PayloadJson, Json);
                if (p is not null)
                {
                    item.CertificateLevelId = p.CertificateLevelId;
                    item.JlptLevelName = ResolveLevelCode(p.CertificateLevelId, p.CertificateLevelCode, levels);
                    item.Word = p.Word;
                    item.Reading = p.Reading;
                    item.Meaning = p.Meaning;
                    item.ExampleSentence = p.ExampleSentence;
                    item.ExampleSentenceMeaning = p.ExampleSentenceMeaning;
                    item.AudioUrl = p.AudioUrl;
                }
            }
            else if (type == ImportEntityType.Kanji)
            {
                var p = JsonSerializer.Deserialize<KanjiImportPayloadResponse>(req.PayloadJson, Json);
                if (p is not null)
                {
                    item.CertificateLevelId = p.CertificateLevelId;
                    item.JlptLevelName = ResolveLevelCode(p.CertificateLevelId, p.CertificateLevelCode, levels);
                    item.Character = p.Character;
                    item.Meaning = p.Meaning;
                    item.SinoVietnamese = p.SinoVietnamese;
                    item.OnYomi = p.OnYomi;
                    item.KunYomi = p.KunYomi;
                    item.StrokeCount = p.StrokeCount > 0 ? p.StrokeCount : null;
                    item.StrokeOrderUrl = p.StrokeOrderImageUrl;
                    item.AudioUrl = p.AudioUrl;
                }
            }
            else if (type == ImportEntityType.Grammar)
            {
                var p = JsonSerializer.Deserialize<GrammarImportPayloadResponse>(req.PayloadJson, Json);
                if (p is not null)
                {
                    item.CertificateLevelId = p.CertificateLevelId;
                    item.JlptLevelName = ResolveLevelCode(p.CertificateLevelId, p.CertificateLevelCode, levels);
                    item.Title = p.Title;
                    item.Structure = p.Structure;
                    item.Explanation = p.UsageNotes;
                    item.ExampleSentence = p.ExampleSentence;
                    item.ExampleSentenceMeaning = p.ExampleSentenceMeaning;
                }
            }
            else if (type == ImportEntityType.Lesson)
            {
                var p = JsonSerializer.Deserialize<LessonImportPayloadResponse>(req.PayloadJson, Json);
                if (p is not null)
                {
                    item.CertificateLevelId = p.CertificateLevelId;
                    item.JlptLevelName = ResolveLevelCode(p.CertificateLevelId, p.CertificateLevelCode, levels);
                    item.LanguageSkillId = p.LanguageSkillId;
                    item.SkillName = p.LanguageSkillId is int skillId ? skills.GetValueOrDefault(skillId) : null;
                    item.Title = p.Title;
                    item.Description = p.Description;
                    item.AudioUrl = p.AudioUrl;
                    item.TopicTitle = p.TopicTitle;
                    item.SortOrder = p.SortOrder;
                    item.EstimatedMinutes = p.EstimatedMinutes;
                }
            }
        }
        catch (JsonException)
        {
            item.Title ??= req.RowKey;
            item.Word ??= req.RowKey;
        }

        return item;
    }

    private static string ResolveLevelCode(int? levelId, string? fallback, IReadOnlyDictionary<int, string> levels)
    {
        if (levelId is > 0 && levels.TryGetValue(levelId.Value, out var code)) return code;
        return fallback ?? string.Empty;
    }

    private static string NormalizeAuthorStatus(ContentApprovalStatus status) => status switch
    {
        ContentApprovalStatus.Approved => "Approved",
        ContentApprovalStatus.PendingReview => "PendingReview",
        ContentApprovalStatus.ChangesRequested => "ChangesRequested",
        ContentApprovalStatus.Rejected => "ChangesRequested",
        ContentApprovalStatus.Draft => "Draft",
        _ => status.ToString(),
    };

    private static string NormalizeUnifiedStatusFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var s = raw.Trim();
        if (s.Equals("ALL", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        if (s.Equals("Rejected", StringComparison.OrdinalIgnoreCase) || s.Equals("ChangesRequested", StringComparison.OrdinalIgnoreCase))
            return "ChangesRequested";
        if (s.Equals("Published", StringComparison.OrdinalIgnoreCase) || s.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            return "Approved";
        if (s.Equals("PendingReview", StringComparison.OrdinalIgnoreCase)) return "PendingReview";
        if (s.Equals("Draft", StringComparison.OrdinalIgnoreCase)) return "Draft";
        return s;
    }

    private static bool MatchesKeyword(UnifiedAuthorContentItem item, string term)
    {
        return Contains(item.Word, term)
            || Contains(item.Reading, term)
            || Contains(item.Meaning, term)
            || Contains(item.Character, term)
            || Contains(item.SinoVietnamese, term)
            || Contains(item.OnYomi, term)
            || Contains(item.KunYomi, term)
            || Contains(item.Structure, term)
            || Contains(item.Title, term)
            || Contains(item.Explanation, term)
            || Contains(item.Description, term)
            || Contains(item.TopicTitle, term)
            || Contains(item.ExampleSentence, term)
            || Contains(item.ExampleSentenceMeaning, term);

        static bool Contains(string? source, string value) =>
            !string.IsNullOrWhiteSpace(source) && source.Contains(value, StringComparison.OrdinalIgnoreCase);
    }

    private static string PrimarySortText(ImportEntityType type, UnifiedAuthorContentItem item) => type switch
    {
        ImportEntityType.Vocabulary => item.Word ?? item.Meaning ?? string.Empty,
        ImportEntityType.Kanji => item.Character ?? item.Meaning ?? string.Empty,
        ImportEntityType.Grammar => item.Structure ?? item.Title ?? string.Empty,
        _ => item.Title ?? string.Empty,
    };

    public async Task<IReadOnlyList<ContentBankEntry>> ListContentBankAsync(ImportEntityType? type,
        ContentApprovalStatus? status, int page, int pageSize, CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        return await uow.ContentBankItems.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.OwnerUserId == userId &&
                (!type.HasValue || item.EntityType == type.Value) &&
                (!status.HasValue || item.Status == status.Value))
            .OrderByDescending(item => item.ModifiedDate ?? item.CreatedDate)
            .ThenByDescending(item => item.Id)
            .Skip((Math.Max(1, page) - 1) * Math.Clamp(pageSize, 1, 100))
            .Take(Math.Clamp(pageSize, 1, 100))
            .Select(item => new ContentBankEntry(item.Id, item.EntityType, item.NaturalKey,
                item.TargetEntityId, item.Status, item.LatestBatchId,
                item.ModifiedDate ?? item.CreatedDate))
            .ToListAsync(ct);
    }

    public Task<ContentBankItem?> GetContentBankItemAsync(int id, CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        return uow.ContentBankItems.Query().AsNoTracking().FirstOrDefaultAsync(item =>
            !item.IsDeleted && item.OwnerUserId == userId && item.Id == id, ct);
    }

    public async Task<IReadOnlyList<ManualContentItem>> ListAsync(ImportEntityType? type, ContentApprovalStatus? status,
        CancellationToken ct, Guid? batchId = null)
    {
        var userId = claims.GetUserClaim().Id;
        var rows = await uow.ContentApprovalRequests.Query().AsNoTracking()
            .Where(x => !x.IsDeleted && x.SubmittedByUserId == userId && (!type.HasValue || x.EntityType == type.Value)
                && (!status.HasValue || x.Status == status.Value) && (!batchId.HasValue || x.BatchId == batchId.Value))
            .OrderByDescending(x => x.ModifiedDate ?? x.SubmittedAt)
            .Select(x => new
            {
                x.Id, x.EntityType, x.RowKey, x.Status, x.SourceFileName, x.SourceRowNumber, x.ReviewNote, x.PayloadJson,
                UpdatedAt = x.ModifiedDate ?? x.CreatedDate ?? x.SubmittedAt,
                x.SubmittedAt,
                x.ReviewedAt,
            })
            .ToListAsync(ct);

        var levelCodes = await uow.CertificateLevels.Query().AsNoTracking()
            .Where(x => !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => x.Code, ct);

        return rows.Select(row =>
        {
            var info = ReadListInfo(row.PayloadJson);
            var levelCode = info?.CertificateLevelId is int lvlId && levelCodes.TryGetValue(lvlId, out var code) ? code : null;
            return new ManualContentItem(row.Id, row.EntityType, row.RowKey, row.Status,
                row.SourceFileName, row.SourceRowNumber, row.ReviewNote, info?.CertificateLevelId, info?.TopicTitle,
                row.UpdatedAt, row.SubmittedAt, row.ReviewedAt, levelCode);
        }).ToList();
    }

    public async Task<IReadOnlyList<AuthorImportBatch>> GetImportBatchesAsync(CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        return await uow.ContentApprovalRequests.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId && item.BatchId != Guid.Empty &&
                (item.SourceFileName.ToLower().EndsWith(".xlsx") || item.SourceFileName.ToLower().EndsWith(".xls") ||
                 item.SourceFileName.ToLower().EndsWith(".zip")))
            .GroupBy(item => new { item.BatchId, item.SourceFileName })
            .OrderByDescending(group => group.Min(item => item.CreatedDate ?? item.SubmittedAt))
            .ThenBy(group => group.Key.BatchId)
            .Select(group => new AuthorImportBatch(group.Key.BatchId, group.Key.SourceFileName,
                group.Min(item => item.CreatedDate ?? item.SubmittedAt), group.Count(),
                group.Count(item => item.Status == ContentApprovalStatus.Draft),
                group.Count(item => item.Status == ContentApprovalStatus.PendingReview),
                group.Count(item => item.Status == ContentApprovalStatus.Approved),
                group.Count(item => item.Status == ContentApprovalStatus.Rejected ||
                                    item.Status == ContentApprovalStatus.ChangesRequested)))
            .ToListAsync(ct);
    }

    public async Task<ApiResponse<JsonElement>> GetAsync(int id, CancellationToken ct)
    {
        var item = await FindMineAsync(id, ct);
        if (item is null) return ApiResponse<JsonElement>.NotFound("Không tìm thấy nội dung.");

        var input = JsonSerializer.Deserialize<JsonElement>(item.PayloadJson);
        if (item.EntityType != ImportEntityType.Lesson || item.Status != ContentApprovalStatus.Approved)
            return ApiResponse<JsonElement>.Success(input);

        var lesson = Read<LessonImportPayloadResponse>(input);
        var published = await uow.Lessons.Query()
            .Where(x => !x.IsDeleted && (item.TargetEntityId.HasValue
                ? x.Id == item.TargetEntityId : x.Title == lesson.Title && x.CertificateLevelId == lesson.CertificateLevelId))
            .OrderBy(x => x.Id).Select(x => new
            {
                x.AudioUrl,
                x.ImageUrl,
                TopicId = x.Topic != null && !x.Topic.IsDeleted ? x.TopicId : null,
                TopicTitle = x.Topic != null && !x.Topic.IsDeleted ? x.Topic.Title : null,
            }).FirstOrDefaultAsync(ct);
        lesson.TopicId = published?.TopicId;
        lesson.TopicTitle = published?.TopicTitle;
        lesson.AudioUrl = published?.AudioUrl;
        lesson.ImageUrl = published?.ImageUrl;
        return ApiResponse<JsonElement>.Success(JsonSerializer.SerializeToElement(lesson));
    }

    public async Task<ApiResponse<int>> SaveAsync(
        ImportEntityType type,
        int? id,
        JsonElement input,
        CancellationToken ct,
        bool submitForReview = false,
        int? targetEntityId = null)
    {
        var userId = claims.GetUserClaim().Id;
        var response = ApiResponse<int>.Fail("Không thể lưu nội dung.");
        await uow.ExecuteContentAuthorWriteAsync(userId, async token =>
            response = await SaveDraftAsync(type, id, input, userId, submitForReview, targetEntityId, token), ct);
        if (response.IsSuccess)
        {
            if (submitForReview)
            {
                if (notifier is not null)
                    await notifier.NotifyAdminsOnRequestCreatedAsync(1, ManualSource, ct);
                if (sidebarNotifier is not null)
                {
                    await sidebarNotifier.NotifyAdminsAsync("manual_content_submitted", ct);
                    await sidebarNotifier.NotifyUsersAsync([userId], "manual_content_submitted", ct);
                }
            }
            else if (sidebarNotifier is not null)
            {
                await sidebarNotifier.NotifyUsersAsync([userId], "manual_content_draft_saved", ct);
            }
        }
        return response;
    }

    private async Task<ApiResponse<int>> SaveDraftAsync(ImportEntityType type, int? id, JsonElement input,
        int userId, bool submitForReview, int? requestedTargetEntityId, CancellationToken ct)
    {
        try
        {
            var source = id is null ? null : await FindMineAsync(id.Value, ct);
            var previousNaturalKey = source is not null && source.Status != ContentApprovalStatus.Approved
                ? ContentBankKey.From(source.EntityType, source.RowKey, source.PayloadJson) : null;
            if (id.HasValue && (source is null || source.EntityType != type))
                return ApiResponse<int>.NotFound("Không tìm thấy nội dung.");
            if (source?.Status == ContentApprovalStatus.PendingReview)
                return ApiResponse<int>.Fail("Nội dung đang chờ duyệt.", HttpStatusCode.Conflict);

            var (payload, rowKey) = await ValidateAsync(type, input, ct);
            if (rowKey.Length > 500)
                return ApiResponse<int>.Fail("Tên hoặc khóa nội dung quá dài.");
            var targetId = source?.TargetEntityId is > 0 ? source.TargetEntityId : null;
            if (targetId is null && source is null && requestedTargetEntityId is > 0)
            {
                var targetExists = type switch
                {
                    ImportEntityType.Vocabulary => await uow.Vocabularies.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value, ct),
                    ImportEntityType.Kanji => await uow.Kanjis.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value, ct),
                    ImportEntityType.Grammar => await uow.GrammarPatterns.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value, ct),
                    ImportEntityType.Lesson => await uow.Lessons.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value, ct),
                    ImportEntityType.PracticeExercise => await uow.PracticeExercises.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value, ct),
                    ImportEntityType.MockTest => await uow.MockTests.Query().AnyAsync(x => !x.IsDeleted && x.Id == requestedTargetEntityId.Value && !x.IsArchivedVersion, ct),
                    _ => false,
                };
                if (!targetExists)
                    return ApiResponse<int>.NotFound("Không tìm thấy học liệu gốc để đề xuất chỉnh sửa.");
                targetId = requestedTargetEntityId;
            }
            if (source?.Status == ContentApprovalStatus.Approved && targetId is null)
            {
                targetId = await ResolveTargetAsync(type, JsonSerializer.Deserialize<JsonElement>(source.PayloadJson), ct);
                if (targetId is null)
                    return ApiResponse<int>.Fail("Không xác định được bản đã xuất bản để cập nhật.", HttpStatusCode.Conflict);
            }
            var existingId = await ResolveTargetAsync(type, JsonSerializer.SerializeToElement(payload), ct);
            if (existingId.HasValue && existingId != targetId)
                return ApiResponse<int>.Fail("Đã có nội dung với thông tin này.", HttpStatusCode.Conflict);

            var open = await uow.ContentApprovalRequests.Query().Where(x => !x.IsDeleted && x.EntityType == type
                && x.Id != id && (x.Status == ContentApprovalStatus.Draft || x.Status == ContentApprovalStatus.PendingReview)
                && (x.SubmittedByUserId == userId || x.Status == ContentApprovalStatus.PendingReview)
                && (x.RowKey == rowKey || (targetId.HasValue && x.TargetEntityId == targetId)))
                .Select(x => new { x.TargetEntityId, x.PayloadJson }).ToListAsync(ct);
            if (open.Any(item => type != ImportEntityType.PracticeExercise ||
                (targetId.HasValue && item.TargetEntityId == targetId) ||
                ReadListInfo(item.PayloadJson)?.CertificateLevelId == ((PracticeExerciseImportPayloadResponse)payload).CertificateLevelId))
                return ApiResponse<int>.Fail("Nội dung này đã có yêu cầu đang chờ duyệt hoặc chưa gửi.", HttpStatusCode.Conflict);

            if (submitForReview && payload is PracticeExerciseImportPayloadResponse exercise)
                await ValidatePracticeExerciseLinksAsync(exercise, userId, null, null, ct);

            var now = DateTime.UtcNow;
            var priorStatus = source?.Status;
            var item = source;
            if (item is null || item.Status == ContentApprovalStatus.Approved)
            {
                item = new ContentApprovalRequest
                {
                    EntityType = type,
                    BatchId = Guid.NewGuid(),
                    SubmittedByUserId = userId,
                    SourceFileName = ManualSource,
                    TargetEntityId = targetId,
                    Action = targetId.HasValue ? ImportRowAction.Modified : ImportRowAction.New,
                    SubmittedAt = now,
                };
                await uow.ContentApprovalRequests.AddAsync(item, ct);
            }
            else if (type == ImportEntityType.Lesson && source!.SourceRowNumber > 0 && source.RowKey != rowKey)
            {
                // The import workflow resolves lesson links by the original title and level.
                return ApiResponse<int>.Fail("Hãy giữ tên và cấp độ của bài học trong bản nháp Excel để giữ liên kết với nội dung đi kèm.");
            }
            else
            {
                ReviewHistoryHelper.EnsurePreviousDecisionRecorded(item);
            }

            item.RowKey = rowKey;
            item.PayloadJson = JsonSerializer.Serialize(payload);
            item.DiffSummaryJson = payload is LessonImportPayloadResponse { TopicTitle: not null } lesson && targetId.HasValue
                ? await DescribeTopicChangeAsync(targetId.Value, lesson.TopicTitle, ct) : null;
            item.Status = submitForReview ? ContentApprovalStatus.PendingReview : ContentApprovalStatus.Draft;
            item.ModifiedDate = now;
            if (submitForReview) item.SubmittedAt = now;
            item.ReviewedAt = null;
            item.ReviewedByName = null;
            item.ReviewNote = null;
            if (submitForReview)
            {
                var actor = await uow.UserAccounts.Query().AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.FirstName, u.LastName })
                    .FirstOrDefaultAsync(ct);
                var actorName = actor is null ? $"User #{userId}" : UserNameHelper.FormatFullName(actor.FirstName, actor.LastName);
                var action = priorStatus is (ContentApprovalStatus.Rejected or ContentApprovalStatus.ChangesRequested)
                    ? "Resubmitted"
                    : "Submitted";
                ReviewHistoryHelper.Append(item, action, priorStatus, ContentApprovalStatus.PendingReview, userId, actorName, now);
            }
            var naturalKey = ContentBankKey.From(type, rowKey, item.PayloadJson);
            if (previousNaturalKey is not null && previousNaturalKey != naturalKey)
            {
                var previousBankItem = await uow.ContentBankItems.Query().FirstOrDefaultAsync(x =>
                    !x.IsDeleted && x.OwnerUserId == userId && x.EntityType == type &&
                    x.NaturalKey == previousNaturalKey, ct);
                if (previousBankItem is not null) previousBankItem.IsDeleted = true;
            }
            var bankItem = await uow.ContentBankItems.Query().FirstOrDefaultAsync(x =>
                !x.IsDeleted && x.OwnerUserId == userId && x.EntityType == type && x.NaturalKey == naturalKey, ct);
            if (bankItem is null)
            {
                bankItem = new ContentBankItem { OwnerUserId = userId, EntityType = type, NaturalKey = naturalKey };
                await uow.ContentBankItems.AddAsync(bankItem, ct);
            }
            bankItem.PayloadJson = item.PayloadJson;
            bankItem.TargetEntityId = item.TargetEntityId;
            bankItem.Status = item.Status;
            bankItem.LatestBatchId = item.BatchId;
            if (audioTranscriptions is not null)
                await audioTranscriptions.QueuePayloadAsync(JsonSerializer.SerializeToElement(payload), userId, ct);
            await uow.SaveChangesAsync(ct);
            return ApiResponse<int>.Success(item.Id);
        }
        catch (JsonException) { return ApiResponse<int>.Fail("Dữ liệu biểu mẫu không hợp lệ."); }
        catch (ArgumentException ex) { return ApiResponse<int>.Fail(ex.Message); }
    }

    public async Task<ApiResponse<bool>> SubmitAsync(int id, CancellationToken ct)
    {
        var result = await SubmitDraftsAsync(id, null, ct);
        return result.IsSuccess ? ApiResponse<bool>.Success(true) : ApiResponse<bool>.Fail(
            result.ErrorMessage ?? "Không thể gửi duyệt.", (HttpStatusCode)result.StatusCode);
    }

    public async Task<ApiResponse<bool>> DeleteDraftAsync(int id, CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        var result = ApiResponse<bool>.NotFound("Không tìm thấy nội dung.");
        await uow.ExecuteContentAuthorWriteAsync(userId, async token =>
        {
            var item = await FindMineAsync(id, token);
            if (item is null) return;
            if (item.Status is not (ContentApprovalStatus.Draft or ContentApprovalStatus.Rejected or ContentApprovalStatus.ChangesRequested))
            {
                result = ApiResponse<bool>.Fail(
                    "Chỉ có thể xóa nội dung chưa gửi duyệt hoặc cần chỉnh sửa.",
                    HttpStatusCode.Conflict);
                return;
            }
            item.IsDeleted = true;
            item.ModifiedDate = DateTime.UtcNow;
            var naturalKey = ContentBankKey.From(item.EntityType, item.RowKey, item.PayloadJson);
            var bankItem = await uow.ContentBankItems.Query().FirstOrDefaultAsync(x =>
                !x.IsDeleted && x.OwnerUserId == userId && x.EntityType == item.EntityType && x.NaturalKey == naturalKey,
                token);
            if (bankItem is not null) bankItem.IsDeleted = true;
            await uow.SaveChangesAsync(token);
            result = ApiResponse<bool>.Success(true);
        }, ct);
        if (sidebarNotifier is not null && result.IsSuccess)
            await sidebarNotifier.NotifyUsersAsync([userId], "manual_content_draft_deleted", ct);
        return result;
    }

    public Task<ApiResponse<int>> SubmitBatchAsync(Guid batchId, CancellationToken ct)
        => batchId == Guid.Empty ? Task.FromResult(ApiResponse<int>.NotFound("Không tìm thấy lô import."))
            : SubmitDraftsAsync(null, batchId, ct);

    public async Task<ApiResponse<AdminPreparedBatchForPublish>> PrepareBatchForAdminPublishAsync(Guid batchId, CancellationToken ct)
    {
        if (batchId == Guid.Empty)
            return ApiResponse<AdminPreparedBatchForPublish>.NotFound("Không tìm thấy lô import.");

        var userId = claims.GetUserClaim().Id;
        var result = ApiResponse<AdminPreparedBatchForPublish>.NotFound("Không tìm thấy lô import.");
        await uow.ExecuteContentAuthorWriteAsync(userId, async token =>
        {
            var items = await uow.ContentApprovalRequests.Query().AsNoTracking()
                .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId && item.BatchId == batchId)
                .OrderBy(item => item.SourceRowNumber).ThenBy(item => item.Id).ToListAsync(token);
            if (items.Count == 0)
            {
                result = ApiResponse<AdminPreparedBatchForPublish>.NotFound("Không tìm thấy lô import.");
                return;
            }

            if (items.Any(item => item.Status == ContentApprovalStatus.Draft))
            {
                var submitResult = await SubmitLoadedDraftsAsync(items, single: false, token);
                if (!submitResult.IsSuccess)
                {
                    result = ApiResponse<AdminPreparedBatchForPublish>.Fail(
                        submitResult.ErrorMessage ?? "Không thể chuẩn bị lô nội dung để xuất bản.",
                        (HttpStatusCode)submitResult.StatusCode);
                    return;
                }
            }

            var refreshed = await uow.ContentApprovalRequests.Query().AsNoTracking()
                .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId && item.BatchId == batchId)
                .Select(item => new { item.Id, item.EntityType, item.Status, item.SourceRowNumber })
                .ToListAsync(token);

            var pendingIds = refreshed
                .Where(item => item.Status == ContentApprovalStatus.PendingReview)
                .OrderBy(item => item.EntityType == ImportEntityType.Lesson ? 0 : 1)
                .ThenBy(item => item.SourceRowNumber)
                .ThenBy(item => item.Id)
                .Select(item => item.Id)
                .ToArray();
            var alreadyApprovedCount = refreshed.Count(item => item.Status == ContentApprovalStatus.Approved);

            if (pendingIds.Length == 0 && alreadyApprovedCount == 0)
            {
                result = ApiResponse<AdminPreparedBatchForPublish>.Fail(
                    "Lô import không có mục nào ở trạng thái nháp hoặc chờ xử lý.",
                    HttpStatusCode.Conflict);
                return;
            }

            result = ApiResponse<AdminPreparedBatchForPublish>.Success(
                new AdminPreparedBatchForPublish(pendingIds, refreshed.Count, alreadyApprovedCount));
        }, ct);

        return result;
    }

    public async Task<(int TotalCount, int ApprovedCount, int RemainingPendingCount)> GetBatchPublishCountsAsync(
        Guid batchId, IReadOnlyCollection<int>? excludedIds, CancellationToken ct)
    {
        if (batchId == Guid.Empty) return (0, 0, 0);

        var userId = claims.GetUserClaim().Id;
        var rows = await uow.ContentApprovalRequests.Query().AsNoTracking()
            .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId && item.BatchId == batchId)
            .Select(item => new { item.Id, item.Status })
            .ToListAsync(ct);

        var excluded = excludedIds is { Count: > 0 } ? excludedIds.ToHashSet() : null;
        var approved = rows.Count(item => item.Status == ContentApprovalStatus.Approved);
        var remaining = rows.Count(item =>
            item.Status == ContentApprovalStatus.PendingReview &&
            (excluded is null || !excluded.Contains(item.Id)));

        return (rows.Count, approved, remaining);
    }

    private async Task<ApiResponse<int>> SubmitDraftsAsync(int? id, Guid? batchId, CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        var result = ApiResponse<int>.NotFound("Không tìm thấy bản nháp hoặc lô import.");
        var batchName = string.Empty;
        await uow.ExecuteContentAuthorWriteAsync(userId, async token =>
        {
            var items = await uow.ContentApprovalRequests.Query().AsNoTracking()
                .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId &&
                    (id.HasValue ? item.Id == id : item.BatchId == batchId))
                .OrderBy(item => item.SourceRowNumber).ThenBy(item => item.Id).ToListAsync(token);
            result = await SubmitLoadedDraftsAsync(items, id.HasValue, token);
            batchName = items.FirstOrDefault()?.SourceFileName ?? string.Empty;
        }, ct);

        if (notifier is not null && result.IsSuccess && result.Result > 0)
            await notifier.NotifyAdminsOnRequestCreatedAsync(result.Result, batchName, ct);
        if (sidebarNotifier is not null && result.IsSuccess && result.Result > 0)
        {
            await sidebarNotifier.NotifyAdminsAsync("manual_content_submitted", ct);
            await sidebarNotifier.NotifyUsersAsync([userId], "manual_content_submitted", ct);
        }
        return result;
    }

    private async Task<ApiResponse<int>> SubmitLoadedDraftsAsync(List<ContentApprovalRequest> items, bool single, CancellationToken ct)
    {
        if (items.Count == 0) return ApiResponse<int>.NotFound("Không tìm thấy bản nháp hoặc lô import.");
        var drafts = items.Where(item => item.Status == ContentApprovalStatus.Draft).ToList();
        if (drafts.Count == 0)
            return single && items[0].Status != ContentApprovalStatus.PendingReview
                ? ApiResponse<int>.Fail("Hãy lưu bản nháp trước khi gửi duyệt.", HttpStatusCode.Conflict)
                : ApiResponse<int>.Success(0);

        var zipDrafts = drafts.Where(item => item.SourceFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zipDrafts.Count > 0)
        {
            var zipTypes = zipDrafts.Select(item => item.EntityType).Distinct().ToArray();
            var zipRowKeys = zipDrafts.Select(item => item.RowKey).Distinct().ToArray();
            var otherPending = await uow.ContentApprovalRequests.Query().AsNoTracking()
                .Where(item => !item.IsDeleted && item.Status == ContentApprovalStatus.PendingReview &&
                    item.BatchId != zipDrafts[0].BatchId && zipTypes.Contains(item.EntityType) &&
                    zipRowKeys.Contains(item.RowKey))
                .Select(item => new { item.EntityType, item.RowKey, item.PayloadJson }).ToListAsync(ct);
            var pendingKeys = otherPending.Select(item => (item.EntityType,
                Key: ContentBankKey.From(item.EntityType, item.RowKey, item.PayloadJson))).ToHashSet();
            foreach (var draft in zipDrafts)
            {
                var naturalKey = ContentBankKey.From(draft.EntityType, draft.RowKey, draft.PayloadJson);
                if (pendingKeys.Contains((draft.EntityType, naturalKey)))
                    return ApiResponse<int>.Fail($"'{draft.RowKey}' đã được gửi duyệt từ một lô khác. Hãy kiểm tra lại ZIP.", HttpStatusCode.Conflict);
            }
        }

        var lessonDraftInfos = drafts.Where(item => item.EntityType == ImportEntityType.Lesson)
            .Select(item => ReadListInfo(item.PayloadJson))
            .ToList();
        var lessonKeys = lessonDraftInfos
            .Select(info => (info?.Title, info?.CertificateLevelId))
            .ToHashSet();
        var topicKeys = lessonDraftInfos
            .Where(info => !string.IsNullOrWhiteSpace(info?.TopicTitle))
            .Select(info => (TopicTitle: info!.TopicTitle!.Trim(), info.CertificateLevelId))
            .ToHashSet();
        if (drafts.Any(item => item.EntityType == ImportEntityType.PracticeExercise))
        {
            var pendingLessons = await uow.ContentApprovalRequests.Query()
                .Where(item => !item.IsDeleted && item.SubmittedByUserId == drafts[0].SubmittedByUserId &&
                    item.EntityType == ImportEntityType.Lesson && item.Status == ContentApprovalStatus.PendingReview)
                .Select(item => item.PayloadJson).ToListAsync(ct);
            var pendingInfos = pendingLessons.Select(ReadListInfo).ToList();
            lessonKeys.UnionWith(pendingInfos.Select(info => (info?.Title, info?.CertificateLevelId)));
            topicKeys.UnionWith(pendingInfos
                .Where(info => !string.IsNullOrWhiteSpace(info?.TopicTitle))
                .Select(info => (TopicTitle: info!.TopicTitle!.Trim(), info.CertificateLevelId)));
        }

        foreach (var item in drafts)
        {
            try
            {
                // Newly created Excel rows have already passed the import validator before they
                // are persisted as Drafts, except PracticeExercises which still validate
                // batch/DB Lesson or Topic references below before submission.
                var zipLessonLink = item.SourceFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                    item.Action == ImportRowAction.Modified && ZipLessonContentLinks.IsLinkOnly(
                        item.EntityType, item.DiffSummaryJson, item.PayloadJson, item.TargetEntityId);
                if (IsExcelImportDraft(item) &&
                    (item.Action == ImportRowAction.New && item.EntityType != ImportEntityType.PracticeExercise ||
                     zipLessonLink))
                {
                    ValidateStoredImportPayload(item);
                    continue;
                }

                var input = JsonSerializer.Deserialize<JsonElement>(item.PayloadJson);
                var (payload, _) = await ValidateAsync(item.EntityType, input, ct);
                if (item.SourceRowNumber > 0)
                {
                    var targetId = await ResolveTargetAsync(item.EntityType, input, ct);
                    var originalTargetId = item.TargetEntityId is > 0 ? item.TargetEntityId : null;
                    if (targetId != originalTargetId)
                        throw new ArgumentException("Học liệu gốc đã thay đổi. Hãy kiểm tra lại bản nháp trước khi gửi.");
                }
                if (payload is PracticeExerciseImportPayloadResponse exercise)
                    await ValidatePracticeExerciseLinksAsync(exercise, drafts[0].SubmittedByUserId, lessonKeys, topicKeys, ct);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                return ApiResponse<int>.Fail($"Không thể gửi '{item.RowKey}': {ex.Message}");
            }
        }

        // The batch can contain thousands of Excel rows. A tracked SaveChanges
        // would issue one UPDATE per row and commonly exceed the browser/proxy
        // timeout. Keep the operation atomic, but update all draft statuses with
        // one parameterized SQL statement.
        var now = DateTime.UtcNow;
        var draftIds = drafts.Select(item => item.Id).ToArray();
        var updatedCount = await uow.ContentApprovalRequests.Query()
            .Where(item => draftIds.Contains(item.Id) && !item.IsDeleted &&
                item.Status == ContentApprovalStatus.Draft)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, ContentApprovalStatus.PendingReview)
                .SetProperty(item => item.SubmittedAt, now), ct);

        if (updatedCount == drafts.Count)
        {
            var keys = drafts.Select(item => ContentBankKey.From(item.EntityType, item.RowKey, item.PayloadJson))
                .Distinct().ToArray();
            var types = drafts.Select(item => item.EntityType).Distinct().ToArray();
            await uow.ContentBankItems.Query()
                .Where(item => !item.IsDeleted && item.OwnerUserId == drafts[0].SubmittedByUserId &&
                    keys.Contains(item.NaturalKey) && types.Contains(item.EntityType))
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status,
                    ContentApprovalStatus.PendingReview), ct);
        }

        return updatedCount == drafts.Count
            ? ApiResponse<int>.Success(updatedCount)
            : ApiResponse<int>.Fail("Một số bản nháp vừa được thao tác bởi yêu cầu khác. Vui lòng tải lại lô import.",
                HttpStatusCode.Conflict);
    }

    private async Task ValidatePracticeExerciseLinksAsync(
        PracticeExerciseImportPayloadResponse exercise,
        int userId,
        HashSet<(string? Title, int? CertificateLevelId)>? batchLessonKeys,
        HashSet<(string TopicTitle, int? CertificateLevelId)>? batchTopicKeys,
        CancellationToken ct)
    {
        var scope = Domain.Enums.PracticeExerciseScopes.Normalize(exercise.Scope);
        if (scope == Domain.Enums.PracticeExerciseScopes.LessonQuickCheck)
        {
            int? lessonLevelId = exercise.CertificateLevelId > 0 ? exercise.CertificateLevelId : null;
            var lessonKnown = batchLessonKeys?.Contains((exercise.LessonTitle, lessonLevelId)) == true;
            if (!lessonKnown)
            {
                lessonKnown = await uow.Lessons.Query().AnyAsync(lesson => !lesson.IsDeleted &&
                    lesson.Title == exercise.LessonTitle && lesson.CertificateLevelId == lessonLevelId, ct);
            }
            if (!lessonKnown)
            {
                var pendingPayloads = await uow.ContentApprovalRequests.Query().AsNoTracking()
                    .Where(item => !item.IsDeleted && item.SubmittedByUserId == userId &&
                        item.EntityType == ImportEntityType.Lesson &&
                        item.Status == ContentApprovalStatus.PendingReview)
                    .Select(item => item.PayloadJson)
                    .ToListAsync(ct);
                lessonKnown = pendingPayloads
                    .Select(ReadListInfo)
                    .Any(info => info?.Title == exercise.LessonTitle && info?.CertificateLevelId == lessonLevelId);
            }
            if (!lessonKnown)
                throw new ArgumentException($"Hãy gửi bài học '{exercise.LessonTitle}' trước hoặc cùng bài luyện tập.");
        }
        else if (scope == Domain.Enums.PracticeExerciseScopes.GroupQuiz)
        {
            var tt = exercise.TopicTitle?.Trim();
            var topicExistsInBatch = !string.IsNullOrWhiteSpace(tt) &&
                batchTopicKeys?.Contains((tt, (int?)exercise.CertificateLevelId)) == true;
            var topicExistsInDb = !topicExistsInBatch && !string.IsNullOrWhiteSpace(tt) &&
                await uow.Topics.Query().AnyAsync(t => !t.IsDeleted && t.Title == tt
                    && (!t.Lessons.Any(l => !l.IsDeleted)
                        || t.Lessons.Any(l => !l.IsDeleted && l.CertificateLevelId == exercise.CertificateLevelId)), ct);
            var topicIdExists = !topicExistsInBatch && !topicExistsInDb && exercise.TopicId.HasValue &&
                await uow.Topics.Query().AnyAsync(t => !t.IsDeleted && t.Id == exercise.TopicId.Value, ct);
            if (!topicExistsInBatch && !topicExistsInDb && !topicIdExists)
                throw new ArgumentException($"Hãy gửi bài học thuộc chặng '{exercise.TopicTitle}' trước hoặc cùng bài luyện tập.");
        }
        else if (scope == Domain.Enums.PracticeExerciseScopes.StageAssessment && exercise.CertificateLevelId <= 0)
        {
            throw new ArgumentException("Bài đánh giá chặng cần cấp độ JLPT hợp lệ.");
        }
    }

    private static bool IsExcelImportDraft(ContentApprovalRequest item) =>
        item.SourceRowNumber > 0 &&
        (item.SourceFileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ||
         item.SourceFileName.EndsWith(".xls", StringComparison.OrdinalIgnoreCase) ||
         item.SourceFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    private static void ValidateStoredImportPayload(ContentApprovalRequest item)
    {
        if (string.IsNullOrWhiteSpace(item.PayloadJson))
            throw new ArgumentException("Payload bản nháp bị rỗng.");

        try
        {
            using var document = JsonDocument.Parse(item.PayloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Payload bản nháp không hợp lệ.");

            var info = ReadListInfo(item.PayloadJson);
            var allowsNoLevel = item.EntityType == ImportEntityType.Lesson ||
                item.EntityType is ImportEntityType.Kanji or ImportEntityType.Vocabulary or ImportEntityType.Grammar
                && !string.IsNullOrWhiteSpace(info?.LessonTitle) ||
                item.EntityType == ImportEntityType.PracticeExercise
                && (!string.IsNullOrWhiteSpace(info?.LessonTitle)
                    || Domain.Enums.PracticeExerciseScopes.Normalize(info?.Scope) == Domain.Enums.PracticeExerciseScopes.SelfPractice);
            if (!allowsNoLevel && info?.CertificateLevelId is not > 0)
                throw new ArgumentException("Payload bản nháp thiếu cấp độ JLPT.");

            if (item.EntityType == ImportEntityType.MockTest)
            {
                var hasSections = false;
                var sections = default(JsonElement);
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!string.Equals(property.Name, "sections", StringComparison.OrdinalIgnoreCase))
                        continue;

                    sections = property.Value;
                    hasSections = true;
                    break;
                }

                if (!hasSections || sections.ValueKind != JsonValueKind.Array || sections.GetArrayLength() == 0)
                    throw new ArgumentException("Đề thi phải có ít nhất một phần thi.");
            }
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("Payload bản nháp không hợp lệ.", ex);
        }
    }

    private Task<ContentApprovalRequest?> FindMineAsync(int id, CancellationToken ct)
    {
        var userId = claims.GetUserClaim().Id;
        return uow.ContentApprovalRequests.Query()
            .SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted && x.SubmittedByUserId == userId, ct);
    }

    private async Task<(object Payload, string RowKey)> ValidateAsync(ImportEntityType type, JsonElement input, CancellationToken ct,
        IReadOnlyDictionary<int, CertificateLevel>? importLevels = null)
    {
        var levelId = Read<LessonImportPayloadResponse>(input).CertificateLevelId;
        var level = importLevels is null
            ? await uow.CertificateLevels.Query().SingleOrDefaultAsync(x => x.Id == levelId && !x.IsDeleted
                && x.CertificateType.IsActive && !x.CertificateType.IsDeleted, ct)
            : levelId is int id ? importLevels.GetValueOrDefault(id) : null;
        var info = Read<ManualListInfo>(input);
        var linkedContent = type is ImportEntityType.Kanji or ImportEntityType.Vocabulary or ImportEntityType.Grammar
            && !string.IsNullOrWhiteSpace(info.LessonTitle) ||
            type == ImportEntityType.PracticeExercise
            && (!string.IsNullOrWhiteSpace(info.LessonTitle)
                || Domain.Enums.PracticeExerciseScopes.Normalize(info.Scope) == Domain.Enums.PracticeExerciseScopes.SelfPractice);
        if (levelId is > 0 && level is null || type != ImportEntityType.Lesson && !linkedContent && level is null)
            throw new ArgumentException("Hãy chọn cấp độ hợp lệ.");

        switch (type)
        {
            case ImportEntityType.Lesson:
                var lesson = Read<LessonImportPayloadResponse>(input);
                if (lesson.ImageUrl is not null) lesson.ImageUrl = MediaUrl(lesson.ImageUrl, "URL ảnh") ?? string.Empty;
                lesson.Title = Required(lesson.Title, "Tên bài học");
                if (lesson.AudioUrl is not null)
                    lesson.AudioUrl = MediaUrl(lesson.AudioUrl, "URL âm thanh") ?? string.Empty;
                lesson.CertificateLevelCode = level?.Code ?? string.Empty;
                if (lesson.LanguageSkillId is int lessonSkillId)
                    await RequireSkillAsync(lessonSkillId, ct);
                lesson.TopicTitle = lesson.TopicId is int topicId
                    ? await uow.Topics.Query().Where(x => x.Id == topicId && !x.IsDeleted)
                        .Select(x => x.Title).SingleOrDefaultAsync(ct)
                        ?? throw new ArgumentException("Chủ đề đã chọn không còn tồn tại.")
                    : NormalizeTopicTitle(lesson.TopicTitle);
                return (lesson, $"{lesson.Title} / {level?.Code ?? "Không cấp độ"}");
            case ImportEntityType.Vocabulary:
                var vocabulary = Read<VocabularyImportPayloadResponse>(input);
                if (vocabulary.ImageUrl is not null) vocabulary.ImageUrl = MediaUrl(vocabulary.ImageUrl, "URL ảnh") ?? string.Empty;
                vocabulary.Word = Required(vocabulary.Word, "Từ vựng");
                vocabulary.Reading = Required(vocabulary.Reading, "Cách đọc");
                vocabulary.Meaning = Required(vocabulary.Meaning, "Nghĩa");
                vocabulary.AudioUrl = MediaUrl(vocabulary.AudioUrl, "URL âm thanh");
                vocabulary.CertificateLevelCode = level?.Code ?? string.Empty;
                return (vocabulary, $"{vocabulary.Word} / {vocabulary.Reading}");
            case ImportEntityType.Kanji:
                var kanji = Read<KanjiImportPayloadResponse>(input);
                if (kanji.ImageUrl is not null) kanji.ImageUrl = MediaUrl(kanji.ImageUrl, "URL ảnh") ?? string.Empty;
                kanji.Character = Required(kanji.Character, "Hán tự");
                kanji.Meaning = Required(kanji.Meaning, "Nghĩa");
                if (kanji.StrokeCount <= 0) throw new ArgumentException("Số nét phải lớn hơn 0.");
                kanji.AudioUrl = MediaUrl(kanji.AudioUrl, "URL âm thanh");
                kanji.StrokeOrderImageUrl = MediaUrl(kanji.StrokeOrderImageUrl, "URL ảnh thứ tự nét");
                kanji.CertificateLevelCode = level?.Code ?? string.Empty;
                return (kanji, kanji.Character);
            case ImportEntityType.Grammar:
                var grammar = Read<GrammarImportPayloadResponse>(input);
                if (grammar.ImageUrl is not null) grammar.ImageUrl = MediaUrl(grammar.ImageUrl, "URL ảnh") ?? string.Empty;
                grammar.Title = Required(grammar.Title, "Tên mẫu ngữ pháp");
                grammar.Structure = Required(grammar.Structure, "Cấu trúc");
                grammar.CertificateLevelCode = level?.Code ?? string.Empty;
                return (grammar, grammar.Title);
            case ImportEntityType.MockTest:
                var test = Read<MockTestImportPayloadResponse>(input);
                await ValidateMockTestAsync(test, level, ct);
                return (test, $"{test.Title} / {level.Code}" +
                    (test.IsPlacementAssessment ? " / Placement" : string.Empty));
            case ImportEntityType.PracticeExercise:
                var exercise = Read<PracticeExerciseImportPayloadResponse>(input);
                await ValidateExerciseAsync(exercise, ct);
                var exTarget = !string.IsNullOrEmpty(exercise.LessonTitle)
                    ? exercise.LessonTitle
                    : (!string.IsNullOrEmpty(exercise.TopicTitle)
                        ? exercise.TopicTitle
                        : level?.Code ?? exercise.LanguageSkillName ?? Domain.Enums.PracticeExerciseScopes.SelfPractice);
                return (exercise, $"{exercise.Title} / {exTarget}");
            default:
                throw new ArgumentException("Loại nội dung không được hỗ trợ.");
        }
    }

    public Task<string?> ValidateImportPayloadAsync(ImportEntityType type, string payloadJson, CancellationToken ct)
        => ValidateImportPayloadAsync(type, payloadJson, ct, null);

    public async Task<string?> ValidateImportPayloadAsync(ImportEntityType type, string payloadJson, CancellationToken ct,
        IReadOnlyDictionary<int, CertificateLevel>? importLevels)
    {
        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            await ValidateAsync(type, document.RootElement, ct, importLevels);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return ex.Message;
        }
    }

    private async Task ValidateMockTestAsync(MockTestImportPayloadResponse test, CertificateLevel level, CancellationToken ct)
    {
        test.Title = Required(test.Title, "Tên đề");
        test.CertificateLevelCode = level.Code;
        if (test.TimeLimitMinutes <= 0) throw new ArgumentException("Thời lượng phải lớn hơn 0.");

        var skills = await uow.LanguageSkills.Query().Where(x => !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var codes = await uow.CertificateSections.Query().Where(x => !x.IsDeleted && x.CertificateLevelId == level.Id)
            .Select(x => x.Code).ToListAsync(ct);
        if (codes.Count == 0)
            throw new ArgumentException($"Cấp độ {level.Code} chưa có phần thi nào được quản trị viên cấu hình.");
        if (test.Sections is not { Count: > 0 }) throw new ArgumentException("Hãy thêm phần thi.");
        var questionOrder = 0;
        for (var i = 0; i < test.Sections.Count; i++)
        {
            var section = test.Sections[i] ?? throw new ArgumentException("Phần thi không hợp lệ.");
            section.Title = Required(section.Title, "Tên phần thi");
            section.SortOrder = i + 1;
            if (!skills.TryGetValue(section.LanguageSkillId, out var skill))
                throw new ArgumentException($"Phần '{section.Title}' chưa có kỹ năng hợp lệ.");
            section.LanguageSkillName = skill;
            if (!codes.Contains(section.CertificateSectionCode))
                throw new ArgumentException($"Hãy chọn mục thi của cấp độ {level.Code} cho phần '{section.Title}'.");
            if (section.Questions is not { Count: > 0 })
                throw new ArgumentException($"Phần '{section.Title}' chưa có câu hỏi.");

            foreach (var question in section.Questions)
            {
                if (question is null) throw new ArgumentException("Câu hỏi không hợp lệ.");
                question.SortOrder = ++questionOrder;
                question.AudioUrl = MediaUrl(question.AudioUrl, $"URL âm thanh câu {questionOrder}");
                question.ImageUrl = MediaUrl(question.ImageUrl, $"URL ảnh câu {questionOrder}");
                question.QuestionText = question.ImageUrl is null
                    ? Required(question.QuestionText, $"Nội dung câu {questionOrder}")
                    : question.QuestionText?.Trim() ?? string.Empty;
                SetOptionOrder(question.Options, allowImage: true);
            }
        }
        var error = ExcelContentImportService.ValidateMockTestPayload(JsonSerializer.Serialize(test), skills,
            new Dictionary<int, string> { [level.Id] = level.Code }, requireFullCoverage: !test.IsPlacementAssessment);
        if (error is not null) throw new ArgumentException(error);
    }

    private async Task ValidateExerciseAsync(PracticeExerciseImportPayloadResponse exercise, CancellationToken ct)
    {
        exercise.Title = Required(exercise.Title, "Tên bài luyện tập");
        exercise.Scope = Domain.Enums.PracticeExerciseScopes.Normalize(exercise.Scope);
        if (!double.IsFinite(exercise.PassingScorePercent) || exercise.PassingScorePercent <= 0 || exercise.PassingScorePercent > 100)
            throw new ArgumentException("Điểm đạt phải từ 1 đến 100%.");
        if (exercise.ImageUrl is not null) exercise.ImageUrl = MediaUrl(exercise.ImageUrl, "URL ảnh bài tập") ?? string.Empty;
        var skillInfo = await RequireSkillInfoAsync(exercise.LanguageSkillId, ct);
        exercise.LanguageSkillName = skillInfo.Name;
        var allowOpenEnded = Handlers.PracticeExerciseImportHandler.IsOpenEndedProductiveSkill(skillInfo.Name, skillInfo.Code);
        if (exercise.LessonId.HasValue)
        {
            exercise.LessonTitle = await uow.Lessons.Query().Where(x => x.Id == exercise.LessonId
                && !x.IsDeleted && x.CertificateLevelId == (exercise.CertificateLevelId > 0 ? exercise.CertificateLevelId : null))
                .Select(x => x.Title).SingleOrDefaultAsync(ct)
                ?? throw new ArgumentException("Bài học không thuộc cấp độ đã chọn.");
        }
        if (exercise.Scope == Domain.Enums.PracticeExerciseScopes.LessonQuickCheck)
        {
            exercise.LessonTitle = Required(exercise.LessonTitle, "Bài học");
        }
        else if (exercise.Scope == Domain.Enums.PracticeExerciseScopes.GroupQuiz)
        {
            exercise.TopicTitle = exercise.TopicId is int tid
                ? await uow.Topics.Query().Where(t => t.Id == tid && !t.IsDeleted).Select(t => t.Title).SingleOrDefaultAsync(ct)
                    ?? throw new ArgumentException("Chặng/Chủ đề không tồn tại.")
                : Required(exercise.TopicTitle, "Chủ đề / Chặng học");
        }
        var passageCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        exercise.Passages ??= [];
        for (var i = 0; i < exercise.Passages.Count; i++)
        {
            var passage = exercise.Passages[i];
            passage.PassageCode = Required(passage.PassageCode, $"Mã đoạn đọc/nghe {i + 1}");
            passage.Title = Required(passage.Title, $"Tiêu đề đoạn đọc/nghe {i + 1}");
            if (!passageCodes.Add(passage.PassageCode))
                throw new ArgumentException("Mã đoạn đọc/nghe không được trùng trong bài luyện tập.");
            passage.AudioUrl = MediaUrl(passage.AudioUrl, $"URL âm thanh đoạn {i + 1}");
            passage.ImageUrl = MediaUrl(passage.ImageUrl, $"URL ảnh đoạn {i + 1}");
            if (string.IsNullOrWhiteSpace(passage.PassageText) && passage.AudioUrl is null && passage.ImageUrl is null)
                throw new ArgumentException($"Đoạn đọc/nghe {i + 1} cần nội dung, âm thanh hoặc hình ảnh.");
            passage.SortOrder = i + 1;
        }
        if (exercise.Questions is not { Count: > 0 }) throw new ArgumentException("Hãy thêm câu hỏi.");
        for (var i = 0; i < exercise.Questions.Count; i++)
        {
            var question = exercise.Questions[i] ?? throw new ArgumentException("Câu hỏi không hợp lệ.");
            question.SortOrder = i + 1;
            if (!double.IsFinite(question.Points) || question.Points <= 0)
                throw new ArgumentException($"Điểm câu {question.SortOrder} phải lớn hơn 0.");
            if (!string.IsNullOrWhiteSpace(question.PassageCode))
            {
                question.PassageCode = question.PassageCode.Trim();
                if (!passageCodes.Contains(question.PassageCode))
                    throw new ArgumentException($"Câu {question.SortOrder} liên kết đoạn đọc/nghe không tồn tại.");
            }
            question.ImageUrl = MediaUrl(question.ImageUrl, $"URL ảnh câu {question.SortOrder}");
            question.QuestionText = question.ImageUrl is null ? Required(question.QuestionText, $"Nội dung câu {question.SortOrder}") : question.QuestionText?.Trim() ?? string.Empty;
            question.Options ??= [];
            if (allowOpenEnded && question.Options.Count == 0)
            {
                // Writing / Speaking self-practice prompts do not require MCQ options.
            }
            else
            {
                SetOptionOrder(question.Options, allowImage: true);
                if (question.Options.Count < 2 || question.Options.Count(x => x.IsCorrect) != 1)
                    throw new ArgumentException($"Câu {question.SortOrder} cần ít nhất 2 đáp án và đúng 1 đáp án đúng.");
            }
        }
    }

    private static void SetOptionOrder(List<ImportOptionPayloadResponse> options, bool allowImage)
    {
        if (options is null) throw new ArgumentException("Danh sách đáp án không hợp lệ.");
        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i] ?? throw new ArgumentException("Đáp án không hợp lệ.");
            option.SortOrder = i + 1;
            option.ImageUrl = allowImage ? MediaUrl(option.ImageUrl, $"URL ảnh đáp án {i + 1}") : null;
            if (!allowImage || string.IsNullOrWhiteSpace(option.ImageUrl))
                option.OptionText = Required(option.OptionText, $"Đáp án {i + 1}");
            else
                option.OptionText ??= string.Empty;
        }
    }

    private async Task<string> RequireSkillAsync(int id, CancellationToken ct) =>
        (await RequireSkillInfoAsync(id, ct)).Name;

    private async Task<(string Name, string? Code)> RequireSkillInfoAsync(int id, CancellationToken ct)
    {
        var row = await uow.LanguageSkills.Query()
            .Where(x => !x.IsDeleted && x.Id == id)
            .Select(x => new { x.Name, x.Code })
            .SingleOrDefaultAsync(ct)
            ?? throw new ArgumentException("Hãy chọn kỹ năng hợp lệ.");
        return (row.Name, row.Code);
    }

    private async Task<string?> DescribeTopicChangeAsync(int lessonId, string title, CancellationToken ct)
    {
        var previous = await uow.Lessons.Query().Where(x => x.Id == lessonId && x.Topic != null && !x.Topic.IsDeleted)
            .Select(x => x.Topic!.Title).SingleOrDefaultAsync(ct) ?? string.Empty;
        return previous == title ? null : JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["topicTitle"] = $"{previous} → {title}",
        });
    }

    internal async Task<bool> HasPublishedTargetAsync(ImportEntityType type, string payloadJson, CancellationToken ct)
    {
        if (type == ImportEntityType.Lesson)
        {
            var lesson = JsonSerializer.Deserialize<LessonImportPayloadResponse>(payloadJson, Json)
                ?? throw new ArgumentException("Thiếu dữ liệu bài học.");
            return await uow.Lessons.Query().AnyAsync(item => !item.IsDeleted && item.Title == lesson.Title &&
                item.CertificateLevelId == lesson.CertificateLevelId, ct);
        }
        return await ResolveTargetAsync(type, JsonSerializer.Deserialize<JsonElement>(payloadJson), ct) is not null;
    }

    private async Task<int?> ResolveTargetAsync(ImportEntityType type, JsonElement input, CancellationToken ct)
    {
        var fields = Read<ManualIdentity>(input);
        IQueryable<int> ids;
        if (type == ImportEntityType.PracticeExercise)
        {
            var scope = Domain.Enums.PracticeExerciseScopes.Normalize(fields.Scope);
            ids = scope switch
            {
                Domain.Enums.PracticeExerciseScopes.GroupQuiz => uow.PracticeExercises.Query().Where(x =>
                    !x.IsDeleted && x.Scope == Domain.Enums.PracticeExerciseScopes.GroupQuiz && x.Title == fields.Title
                    && x.Topic != null && !x.Topic.IsDeleted && x.Topic.Title == fields.TopicTitle
                    && (fields.CertificateLevelId.GetValueOrDefault() <= 0 || x.CertificateLevelId == fields.CertificateLevelId)).Select(x => x.Id),
                Domain.Enums.PracticeExerciseScopes.StageAssessment => uow.PracticeExercises.Query().Where(x =>
                    !x.IsDeleted && x.Scope == Domain.Enums.PracticeExerciseScopes.StageAssessment && x.Title == fields.Title
                    && x.CertificateLevelId == fields.CertificateLevelId).Select(x => x.Id),
                Domain.Enums.PracticeExerciseScopes.SelfPractice => uow.PracticeExercises.Query().Where(x =>
                    !x.IsDeleted && x.Scope == Domain.Enums.PracticeExerciseScopes.SelfPractice && x.Title == fields.Title
                    && (fields.CertificateLevelId.GetValueOrDefault() <= 0
                        ? x.CertificateLevelId == null
                        : x.CertificateLevelId == fields.CertificateLevelId)).Select(x => x.Id),
                _ => uow.PracticeExercises.Query().Where(x =>
                    !x.IsDeleted && x.Scope == Domain.Enums.PracticeExerciseScopes.LessonQuickCheck && x.Title == fields.Title
                    && x.Lesson != null && !x.Lesson.IsDeleted && x.Lesson.Title == fields.LessonTitle
                    && x.Lesson.CertificateLevelId == fields.CertificateLevelId).Select(x => x.Id),
            };
        }
        else
        {
            ids = type switch
            {
                ImportEntityType.Lesson => uow.Lessons.Query().Where(x => !x.IsDeleted
                    && x.Title == fields.Title && (fields.CertificateLevelId.GetValueOrDefault() <= 0
                        ? x.CertificateLevelId == null : x.CertificateLevelId == fields.CertificateLevelId)).Select(x => x.Id),
                ImportEntityType.MockTest => uow.MockTests.Query().Where(x => !x.IsDeleted
                    && !x.IsArchivedVersion && x.Title == fields.Title
                    && x.CertificateLevelId == fields.CertificateLevelId
                    && x.ExamKind == (fields.IsPlacementAssessment
                        ? ExamKind.Placement : ExamKind.FullMockTest)).Select(x => x.Id),
                ImportEntityType.Kanji => uow.Kanjis.Query().Where(x => !x.IsDeleted && x.Character == fields.Character).Select(x => x.Id),
                ImportEntityType.Vocabulary => uow.Vocabularies.Query().Where(x => !x.IsDeleted
                    && x.Word == fields.Word && x.Reading == fields.Reading).Select(x => x.Id),
                ImportEntityType.Grammar => uow.GrammarPatterns.Query().Where(x => !x.IsDeleted && x.Title == fields.Title).Select(x => x.Id),
                _ => throw new ArgumentException("Loại nội dung không được hỗ trợ.")
            };
        }
        var matches = await ids.Take(2).ToListAsync(ct);
        if (matches.Count > 1) throw new ArgumentException("Có nhiều bản đã xuất bản trùng thông tin. Hãy kiểm tra lại.");
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string? MediaUrl(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (!Helpers.AllowedMediaUrlPolicy.IsApprovedMediaUrl(trimmed))
            throw new ArgumentException($"{label} phải là URL media hợp lệ trên storage được phép.");
        return trimmed;
    }

    internal static string? NormalizeTopicTitle(string? value)
    {
        var title = value?.Trim().Normalize();
        if (title is { Length: > 300 }) throw new ArgumentException("Tên chủ đề tối đa 300 ký tự.");
        return title;
    }

    internal static ManualListInfo? ReadListInfo(string? payload)
    {
        if (payload is null) return null;
        try { return JsonSerializer.Deserialize<ManualListInfo>(payload, Json); }
        catch (JsonException) { return null; }
    }

    private static T Read<T>(JsonElement input) where T : class =>
        input.Deserialize<T>(Json) ?? throw new ArgumentException("Thiếu dữ liệu nội dung.");

    private static string Required(string? value, string label) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"{label} không được để trống.") : value.Trim();

    private sealed record ManualIdentity(string? Title, string? Character, string? Word, string? Reading,
        string? LessonTitle, int? CertificateLevelId, string? Scope = null, string? TopicTitle = null,
        bool IsPlacementAssessment = false);

    internal sealed record ManualListInfo(int? CertificateLevelId, string? TopicTitle, string? Title,
        string? LessonTitle = null, string? Scope = null);
}

public sealed record AdminPreparedBatchForPublish(IReadOnlyList<int> PendingRequestIds, int TotalCount, int AlreadyApprovedCount);
public sealed record ManualContentItem(int Id, ImportEntityType EntityType, string RowKey, ContentApprovalStatus Status,
    string SourceFileName, int SourceRowNumber, string? ReviewNote, int? CertificateLevelId, string? TopicTitle,
    DateTime? UpdatedAt = null, DateTime? SubmittedAt = null, DateTime? ReviewedAt = null, string? CertificateLevelCode = null);
public sealed record AuthorImportBatch(Guid BatchId, string SourceFileName, DateTime SavedAt, int ItemCount, int DraftCount,
    int PendingCount, int ApprovedCount, int RejectedCount);
