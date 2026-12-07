"""Generate reviewable PostgreSQL SQL from the supplied RikiPath ZIP workbooks.

This program reads source archives only. It never connects to a database or uploads files.
"""
from collections import Counter, defaultdict
from hashlib import sha256
from pathlib import Path
import csv
import re
import uuid
from zipfile import ZipFile

from analyze_sources import FILES, ROOT, rows

OUT = Path(__file__).resolve().parent
SOURCE_NAMES = [
    'cert_n5_n4', 'cert_n3_n2', 'topic_1', 'topic_2', 'practice',
    'placement_n5', 'placement_n4', 'placement_n3',
]
SLUG = {
    'cert_n5_n4': 'certificate_n5_n4',
    'cert_n3_n2': 'certificate_n3_n2',
    'topic_1': 'topic_part_1',
    'topic_2': 'topic_part_2',
    'practice': 'practice_n5_n2',
    'placement_n5': 'placement_n5',
    'placement_n4': 'placement_n4',
    'placement_n3': 'placement_n3',
}

def q(value):
    if value is None:
        return 'NULL'
    if isinstance(value, bool):
        return 'TRUE' if value else 'FALSE'
    if isinstance(value, (int, float)):
        return str(value)
    return "'" + str(value).replace("'", "''") + "'"

def unpad(text):
    if text is None:
        return None
    return re.sub(r'(?<![\d])0+([1-9]\d*)(?!\d)', lambda m: m.group(1), str(text))

def lesson_title(original, level):
    title = unpad(original)
    if level not in ('N5', 'N4', 'N3'):
        return title
    match = re.match(r'^.*?\b(\d+)\s*[-–]\s*(.+)$', title)
    if match is None:
        raise ValueError(f'Cannot normalize lesson title for {level}: {original!r}')
    return f'Bài {int(match.group(1))} - {match.group(2).strip()}'

def stable_uuid(key):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, 'rikipath-content:' + key))

def fp(*parts):
    return sha256('\x1f'.join(str(x or '') for x in parts).encode('utf-8')).hexdigest()

class Writer:
    def __init__(self):
        self.lines = []
        self.media_paths = set()
        self.missing_media = []
        self.archive_entries = {}
        for source in SOURCE_NAMES:
            with ZipFile(ROOT / FILES[source]) as z:
                self.archive_entries[source] = set(z.namelist())

    def add(self, line=''):
        self.lines.append(line)

    def media(self, source, value):
        if value is None or str(value).strip() == '':
            return 'NULL'
        value = str(value).strip().replace('\\', '/')
        if value.startswith(('http://', 'https://')):
            return q(value)
        if value not in self.archive_entries[source]:
            matches = [other for other, files in self.archive_entries.items() if value in files]
            if matches:
                source = matches[0]
            else:
                self.missing_media.append((source, value))
                return 'NULL'
        self.media_paths.add((source, value))
        return f"v_media_base || {q('/' + SLUG[source] + '/' + value)}"

    def insert_returning(self, table, fields, values, var):
        self.add(f'    INSERT INTO "{table}" ({", ".join(chr(34) + x + chr(34) for x in fields)})')
        self.add(f'    VALUES ({", ".join(map(str, values))}) RETURNING "Id" INTO {var};')

def data():
    cert = []
    for source in ('cert_n5_n4', 'cert_n3_n2'):
        book = 'Certificate Lesson.xlsx'
        sheets = {s: rows(ROOT / FILES[source], book, s) for s in ('Lesson','Kanji','Grammar Pattern','Vocabulary')}
        cert.append((source, sheets))
    topic = []
    for source in ('topic_1', 'topic_2'):
        book = 'Topic Lesson.xlsx'
        sheets = {s: rows(ROOT / FILES[source], book, s) for s in ('Topic','Lesson','Kanji','Grammar Pattern','Vocabulary')}
        topic.append((source, sheets))
    source = 'practice'
    practice = {s: rows(ROOT / FILES[source], 'PracticeExercise.xlsx', s) for s in ('PracticeExercise','PracticePassage','PracticeQuestion')}
    placement = []
    for source in ('placement_n5', 'placement_n4', 'placement_n3'):
        with ZipFile(ROOT / FILES[source]) as z:
            books = sorted(n for n in z.namelist() if n.endswith('.xlsx'))
        for book in books:
            sheets = {s: rows(ROOT / FILES[source], book, s) for s in ('Placement Test','Placement Section','Placement Passage','Placement Question')}
            placement.append((source, book, sheets))
    return cert, topic, practice, placement

def preflight(w, cert, placement):
    w.add('-- Generated from eight distinct ZIP archives; the second N3-N2 archive is identical.')
    w.add('-- Review media_manifest.csv and upload files before running this script.')
    w.add('-- Replace the URL below with the public URL of the upload folder, without a trailing slash.')
    w.add('-- SQL does not upload files to object storage.')
    w.add('BEGIN;')
    w.add('DO $rikipath$')
    w.add('DECLARE')
    w.add("    v_media_base text := 'https://REPLACE_WITH_STORAGE_URL/import-media';")
    w.add('    v_level_id integer; v_skill_id integer; v_topic_id integer;')
    w.add('    v_lesson_id integer; v_item_id integer; v_exercise_id integer;')
    w.add('    v_passage_id integer; v_question_id integer; v_test_id integer;')
    w.add('    v_section_id integer; v_cert_section_id integer;')
    w.add('BEGIN')
    w.add("    IF v_media_base LIKE '%REPLACE_WITH_STORAGE_URL%' THEN")
    w.add("        RAISE EXCEPTION 'Set v_media_base to the uploaded media folder URL before running.';")
    w.add('    END IF;')
    w.add('    PERFORM pg_advisory_xact_lock(7145772);')
    levels = sorted({x['Certificate Level Code'] for _, ss in cert for x in ss['Lesson']} | {x['Certificate Level Code'] for _, _, ss in placement for x in ss['Placement Test']})
    for level in levels:
        w.add(f'    IF (SELECT count(*) FROM "CertificateLevels" WHERE "Code" = {q(level)} AND NOT "IsDeleted") <> 1 THEN')
        w.add(f"        RAISE EXCEPTION 'Expected exactly one active CertificateLevel {level}';")
        w.add('    END IF;')
    for skill in ('KANJI','GRAMMAR','VOCABULARY','READING','LISTENING'):
        w.add(f'    IF (SELECT count(*) FROM "LanguageSkills" WHERE upper("Code") = {q(skill)} AND NOT "IsDeleted") <> 1 THEN')
        w.add(f"        RAISE EXCEPTION 'Expected exactly one active LanguageSkill {skill}';")
        w.add('    END IF;')
    codes = sorted({x['Section Code'] for _, _, ss in placement for x in ss['Placement Section']})
    for code in codes:
        w.add(f'    IF (SELECT count(*) FROM "CertificateSections" WHERE "Code" = {q(code)} AND NOT "IsDeleted") <> 1 THEN')
        w.add(f"        RAISE EXCEPTION 'Expected exactly one active CertificateSection {code}';")
        w.add('    END IF;')

def select_level_skill(w, level, skill=None):
    w.add(f'    SELECT "Id" INTO v_level_id FROM "CertificateLevels" WHERE "Code" = {q(level)} AND NOT "IsDeleted";')
    if skill:
        w.add(f'    SELECT "Id" INTO v_skill_id FROM "LanguageSkills" WHERE upper("Code") = {q(skill)} AND NOT "IsDeleted";')

def lesson_upsert(w, source, row, level=None, topic=None):
    old = row['Title']
    new = lesson_title(old, level) if level else unpad(old)
    image_url = w.media(source,row.get('ImageUrl'))
    audio_url = w.media(source,row.get('AudioUrl'))
    if level:
        select_level_skill(w, level, row['Language Skill Code'])
        condition = f'"CertificationLevelId" = v_level_id AND "Title" IN ({q(old)}, {q(new)})'
        topic_id = 'NULL'
        level_id = 'v_level_id'
        skill_id = 'v_skill_id'
    else:
        w.add(f'    SELECT "Id" INTO v_topic_id FROM "Topics" WHERE "Title" = {q(topic)} AND NOT "IsDeleted";')
        condition = f'"TopicId" = v_topic_id AND "Title" IN ({q(old)}, {q(new)})'
        topic_id = 'v_topic_id'
        level_id = 'NULL'
        skill_id = 'NULL'
    w.add(f'    IF (SELECT count(*) FROM "Lessons" WHERE {condition} AND NOT "IsDeleted") > 1 THEN')
    w.add(f'        RAISE EXCEPTION {q("Ambiguous old/new lesson: " + str(old))};')
    w.add('    END IF;')
    w.add(f'    SELECT "Id" INTO v_lesson_id FROM "Lessons" WHERE {condition} AND NOT "IsDeleted" LIMIT 1;')
    w.add('    IF v_lesson_id IS NULL THEN')
    w.insert_returning('Lessons',
        ['Title','Description','ImageUrl','AudioUrl','SortOrder','EstimatedMinutes','TopicId','CertificationLevelId','SkillId','Status','Version','SourceProvenance','IsDeleted'],
        [q(new),q(row.get('Description')),image_url,audio_url,q(row.get('Sort Order') or 1),q(row.get('Estimated Minutes') or 15),topic_id,level_id,skill_id,q('Published'),'1',q(FILES[source]),'FALSE'],
        'v_lesson_id')
    w.add('    ELSE')
    w.add(f'        UPDATE "Lessons" SET "Title" = {q(new)} WHERE "Id" = v_lesson_id AND "Title" <> {q(new)};')
    w.add('    END IF;')
    if image_url != 'NULL' or audio_url != 'NULL':
        w.add(f'    UPDATE "Lessons" SET "ImageUrl" = COALESCE("ImageUrl", {image_url}), "AudioUrl" = COALESCE("AudioUrl", {audio_url}) WHERE "Id" = v_lesson_id AND ("ImageUrl" IS NULL OR "AudioUrl" IS NULL);')
    return new

def item_upsert(w, source, kind, row):
    if kind == 'Kanji':
        table, key_col, key = 'Kanjis','Character',row['Character']
        fields = ['Character','Meaning','SinoVietnamese','OnYomi','KunYomi','StrokeCount','StrokeOrderImageUrl','ImageUrl','AudioUrl','Status','Version','IsDeleted']
        vals = [q(row['Character']),q(row['Meaning']),q(row.get('Sino Vietnamese')),q(row.get('OnYomi')),q(row.get('KunYomi')),q(row.get('Stroke Count') or 0),w.media(source,row.get('Stroke Order ImageUrl')),w.media(source,row.get('ImageUrl')),w.media(source,row.get('AudioUrl')),q('Published'),'1','FALSE']
        link, ref = 'LessonKanjis','KanjiEntryId'
    elif kind == 'Grammar Pattern':
        table, key_col, key = 'GrammarPatterns','Title',row['Title']
        fields = ['Title','Structure','UsageNotes','ExampleSentence','ExampleSentenceMeaning','Status','Version','IsDeleted']
        vals = [q(row['Title']),q(row.get('Structure') or ''),q(row.get('Usage Notes')),q(row.get('Example Sentence')),q(row.get('Example Sentence Meaning')),q('Published'),'1','FALSE']
        link, ref = 'LessonGrammars','GrammarPointId'
    else:
        table, key_col, key = 'Vocabularies','Word',row['Word']
        fields = ['Word','Reading','Meaning','ExampleSentence','ExampleSentenceMeaning','ImageUrl','AudioUrl','Status','Version','IsDeleted']
        vals = [q(row['Word']),q(row.get('Reading') or ''),q(row['Meaning']),q(row.get('Example Sentence')),q(row.get('Example Sentence Meaning')),w.media(source,row.get('ImageUrl')),w.media(source,row.get('AudioUrl')),q('Published'),'1','FALSE']
        link, ref = 'LessonVocabularies','VocabularyEntryId'
    cond = f'"{key_col}" = {q(key)} AND NOT "IsDeleted"'
    if kind == 'Vocabulary':
        cond += f' AND "Reading" = {q(row.get("Reading") or "")}'
    w.add(f'    SELECT "Id" INTO v_item_id FROM "{table}" WHERE {cond} ORDER BY "Id" LIMIT 1;')
    w.add('    IF v_item_id IS NULL THEN')
    w.insert_returning(table, fields, vals, 'v_item_id')
    w.add('    END IF;')
    if kind == 'Kanji' and any(vals[i] != 'NULL' for i in (6,7,8)):
        w.add(f'    UPDATE "Kanjis" SET "StrokeOrderImageUrl" = COALESCE("StrokeOrderImageUrl", {vals[6]}), "ImageUrl" = COALESCE("ImageUrl", {vals[7]}), "AudioUrl" = COALESCE("AudioUrl", {vals[8]}) WHERE "Id" = v_item_id;')
    elif kind == 'Vocabulary' and (vals[5] != 'NULL' or vals[6] != 'NULL'):
        w.add(f'    UPDATE "Vocabularies" SET "ImageUrl" = COALESCE("ImageUrl", {vals[5]}), "AudioUrl" = COALESCE("AudioUrl", {vals[6]}) WHERE "Id" = v_item_id;')
    w.add(f'    INSERT INTO "{link}" ("LessonId", "{ref}") VALUES (v_lesson_id, v_item_id) ON CONFLICT DO NOTHING;')

def lessons_and_content(w, cert, topic):
    lesson_map = {}
    counts = Counter()
    topic_order = 0
    for source, ss in topic:
        for row in ss['Topic']:
            topic_order += 1
            title = unpad(row['Title'])
            w.add(f'    INSERT INTO "Topics" ("Title","Description","SortOrder","IsDeleted")')
            w.add(f'    SELECT {q(title)}, {q(row.get("Description"))}, {topic_order}, FALSE')
            w.add(f'    WHERE NOT EXISTS (SELECT 1 FROM "Topics" WHERE "Title" = {q(title)} AND NOT "IsDeleted");')
            counts['topics'] += 1
    for source, ss in cert + topic:
        is_cert = source.startswith('cert_')
        content = defaultdict(list)
        for kind in ('Kanji','Grammar Pattern','Vocabulary'):
            for row in ss[kind]:
                key = (row['Lesson Title'], row.get('Certificate Level Code')) if is_cert else (row['Lesson Title'],None)
                content[key].append((kind,row))
        for row in ss['Lesson']:
            level = row['Certificate Level Code'] if is_cert else None
            original = row['Title']
            new = lesson_upsert(w, source, row, level, row.get('Topic Title'))
            if is_cert:
                lesson_map[original] = (level,new)
            counts['lessons'] += 1
            for kind, item in content.pop((original,level) if is_cert else (original,None), []):
                item_upsert(w, source, kind, item)
                counts[kind] += 1
        if content:
            raise ValueError(f'Unmatched lesson item references: {source} {list(content)[:3]}')
    return lesson_map, counts

def practice_exercise(w, row, lesson_map):
    old_lesson = row['Lesson Title']
    level, new_lesson = lesson_map[old_lesson]
    select_level_skill(w, level, row['Language Skill Code'])
    w.add(f'    SELECT "Id" INTO v_lesson_id FROM "Lessons" WHERE "CertificationLevelId" = v_level_id AND "Title" = {q(new_lesson)} AND NOT "IsDeleted";')
    old_title = row['Exercise Title']
    if not old_title.startswith(old_lesson):
        raise ValueError(f'Exercise title does not start with its lesson title: {old_title}')
    new_title = new_lesson + unpad(old_title[len(old_lesson):])
    cond = f'"LessonId" = v_lesson_id AND "Title" IN ({q(old_title)}, {q(new_title)}) AND NOT "IsDeleted"'
    w.add(f'    IF (SELECT count(*) FROM "PracticeExercises" WHERE {cond}) > 1 THEN')
    w.add(f'        RAISE EXCEPTION {q("Ambiguous old/new practice exercise: " + old_title)};')
    w.add('    END IF;')
    w.add(f'    SELECT "Id" INTO v_exercise_id FROM "PracticeExercises" WHERE {cond} LIMIT 1;')
    w.add('    IF v_exercise_id IS NULL THEN')
    w.insert_returning('PracticeExercises',
        ['Title','Description','Scope','LessonId','CertificateLevelId','LanguageSkillId','SortOrder','PassingScorePercent','IsDeleted'],
        [q(new_title),q(row.get('Exercise Description')),q('LessonQuickCheck'),'v_lesson_id','v_level_id','v_skill_id',q(row.get('Exercise Sort Order') or 1),'70','FALSE'],
        'v_exercise_id')
    w.add('    ELSE')
    w.add(f'        UPDATE "PracticeExercises" SET "Title" = {q(new_title)}, "PassingScorePercent" = 70 WHERE "Id" = v_exercise_id AND ("Title" <> {q(new_title)} OR "PassingScorePercent" <> 70);')
    w.add('    END IF;')
    return new_title

def practice_passage(w, row, source, index):
    title = unpad(row['Title'])
    code = 'P-' + fp(row['Exercise Title'],row['Title'])[:30]
    audio_url = w.media(source,row.get('AudioUrl'))
    image_url = w.media(source,row.get('ImageUrl'))
    cond = f'"PracticeExerciseId" = v_exercise_id AND "PassageCode" = {q(code)} AND NOT "IsDeleted"'
    w.add(f'    SELECT "Id" INTO v_passage_id FROM "ContentPassages" WHERE {cond} LIMIT 1;')
    w.add('    IF v_passage_id IS NULL THEN')
    w.add(f'        SELECT "Id" INTO v_passage_id FROM "ContentPassages" WHERE "PracticeExerciseId" = v_exercise_id AND "Title" IN ({q(row["Title"])}, {q(title)}) AND NOT "IsDeleted" ORDER BY "Id" LIMIT 1;')
    w.add('    END IF;')
    w.add('    IF v_passage_id IS NULL THEN')
    w.insert_returning('ContentPassages',
        ['PassageIdentity','PassageCode','Title','PassageText','Instructions','ListeningSection','AudioUrl','AudioTranscript','ImageUrl','SortOrder','ContentFingerprint','PracticeExerciseId','Version','IsArchivedVersion','IsDeleted'],
        [q(stable_uuid('practice-passage:'+code))+'::uuid',q(code),q(title),q(row.get('Passage Text')),q(row.get('Instructions')),q(row.get('Listening Section')),audio_url,q(row.get('Audio Transcript')),image_url,q(index),q(fp(code,row.get('Passage Text'))),'v_exercise_id','1','FALSE','FALSE'],
        'v_passage_id')
    w.add('    END IF;')
    w.add(f'    UPDATE "ContentPassages" SET "Title" = {q(title)}, "SortOrder" = {index} WHERE "Id" = v_passage_id AND ("Title" <> {q(title)} OR "SortOrder" <> {index});')
    if audio_url != 'NULL' or image_url != 'NULL':
        w.add(f'    UPDATE "ContentPassages" SET "AudioUrl" = COALESCE("AudioUrl", {audio_url}), "ImageUrl" = COALESCE("ImageUrl", {image_url}) WHERE "Id" = v_passage_id;')

def practice_question(w, row, source, index, options, passage_title=None):
    image_url = w.media(source,row.get('ImageUrl'))
    if passage_title is not None:
        title = unpad(passage_title)
        w.add(f'    SELECT "Id" INTO v_passage_id FROM "ContentPassages" WHERE "PracticeExerciseId" = v_exercise_id AND "Title" = {q(title)} AND NOT "IsDeleted" ORDER BY "Id" LIMIT 1;')
        w.add('    IF v_passage_id IS NULL THEN RAISE EXCEPTION '+q('Missing practice passage: '+passage_title)+'; END IF;')
        passage_id = 'v_passage_id'
    else:
        passage_id = 'NULL'
    text = row['Question Text']
    cond = f'"PracticeExerciseId" = v_exercise_id AND "QuestionText" = {q(text)} AND "ContentPassageId" IS NOT DISTINCT FROM {passage_id} AND NOT "IsDeleted"'
    w.add(f'    SELECT "Id" INTO v_question_id FROM "PracticeQuestions" WHERE {cond} ORDER BY "Id" LIMIT 1;')
    w.add('    IF v_question_id IS NULL THEN')
    w.insert_returning('PracticeQuestions',
        ['QuestionText','Explanation','ImageUrl','SortOrder','Points','PracticeExerciseId','ContentPassageId','IsDeleted'],
        [q(text),q(row.get('Explanation')),image_url,q(index),q(row.get('Points') or 1),'v_exercise_id',passage_id,'FALSE'],
        'v_question_id')
    w.add('    END IF;')
    w.add(f'    UPDATE "PracticeQuestions" SET "SortOrder" = {index} WHERE "Id" = v_question_id AND "SortOrder" <> {index};')
    if image_url != 'NULL':
        w.add(f'    UPDATE "PracticeQuestions" SET "ImageUrl" = COALESCE("ImageUrl", {image_url}) WHERE "Id" = v_question_id AND "ImageUrl" IS NULL;')
    for i, (option_text, option_image, correct) in enumerate(options,1):
        if option_text is None and option_image is None:
            if correct:
                raise ValueError(f'Correct option {i} is empty for {text}')
            continue
        option_image_url = w.media(source,option_image)
        w.add('    INSERT INTO "PracticeQuestionOptions" ("OptionText","ImageUrl","IsCorrect","SortOrder","PracticeQuestionId","IsDeleted")')
        w.add(f'    SELECT {q(option_text or "")}, {option_image_url}, {q(correct)}, {i}, v_question_id, FALSE')
        w.add(f'    WHERE NOT EXISTS (SELECT 1 FROM "PracticeQuestionOptions" WHERE "PracticeQuestionId" = v_question_id AND "SortOrder" = {i} AND NOT "IsDeleted");')
        if option_image_url != 'NULL':
            w.add(f'    UPDATE "PracticeQuestionOptions" SET "ImageUrl" = {option_image_url} WHERE "PracticeQuestionId" = v_question_id AND "SortOrder" = {i} AND "ImageUrl" IS NULL AND NOT "IsDeleted";')

def practices(w, practice, lesson_map):
    flat_by = defaultdict(list)
    for row in practice['PracticeExercise']:
        flat_by[row['Exercise Title']].append(row)
    passages_by = defaultdict(list)
    for row in practice['PracticePassage']:
        passages_by[row['Exercise Title']].append(row)
    questions_by = defaultdict(list)
    for row in practice['PracticeQuestion']:
        questions_by[row['Exercise Title']].append(row)
    if (set(passages_by) | set(questions_by)) - set(flat_by):
        raise ValueError('Practice child references missing exercises')
    for old_title, group in flat_by.items():
        practice_exercise(w,group[0],lesson_map)
        for i,row in enumerate(passages_by.get(old_title,[]),1):
            practice_passage(w,row,'practice',i)
        index = 0
        for row in group:
            index += 1
            opts = [(row[f'Option {j}'],None,j == int(row['Correct Option Number'])) for j in range(1,5)]
            practice_question(w,row,'practice',index,opts)
        for row in questions_by.get(old_title,[]):
            index += 1
            correct = {int(v) for v in re.findall(r'\d+',str(row['Correct Options']))}
            opts = [(row.get(f'Option {j} Text'),row.get(f'Option {j} ImageUrl'),j in correct) for j in range(1,5)]
            practice_question(w,row,'practice',index,opts,row.get('Passage Title'))
    return Counter(exercises=len(flat_by), passages=len(practice['PracticePassage']), questions=len(practice['PracticeExercise'])+len(practice['PracticeQuestion']))

def placement_test(w, source, book, ss):
    test = ss['Placement Test']
    if len(test) != 1:
        raise ValueError(f'Expected one placement test in {book}')
    test = test[0]
    level = test['Certificate Level Code']
    select_level_skill(w,level)
    old_title = test['Title']
    new_title = unpad(old_title)
    cond = f'"CertificationLevelId" = v_level_id AND "ExamKind" = 1 AND "Title" IN ({q(old_title)}, {q(new_title)}) AND NOT "IsDeleted" AND NOT "IsArchivedVersion"'
    w.add(f'    IF (SELECT count(*) FROM "MockTests" WHERE {cond}) > 1 THEN RAISE EXCEPTION {q("Ambiguous placement test: "+old_title)}; END IF;')
    w.add(f'    SELECT "Id" INTO v_test_id FROM "MockTests" WHERE {cond} LIMIT 1;')
    w.add('    IF v_test_id IS NULL THEN')
    w.insert_returning('MockTests',
        ['Title','Description','TimeLimitMinutes','CertificationLevelId','ExamKind','Version','IsArchivedVersion','IsManagedWorkflow','SourceType','SourceReference','IsDeleted'],
        [q(new_title),q(test.get('Description')),q(test['Time Limit Minutes']),'v_level_id','1','1','FALSE','FALSE',q('ImportExcel'),q(FILES[source]+':'+book),'FALSE'],
        'v_test_id')
    w.add('    ELSE')
    w.add(f'        UPDATE "MockTests" SET "Title" = {q(new_title)} WHERE "Id" = v_test_id AND "Title" <> {q(new_title)};')
    w.add('    END IF;')
    passages_by_section = defaultdict(list)
    for p in ss['Placement Passage']:
        passages_by_section[p['Section Code']].append(p)
    questions_by_section = defaultdict(list)
    for quest in ss['Placement Question']:
        questions_by_section[quest['Section Code']].append(quest)
    codes = {x['Section Code'] for x in ss['Placement Section']}
    if (set(passages_by_section) | set(questions_by_section)) - codes:
        raise ValueError(f'Unknown section reference in {book}')
    for section_index, s in enumerate(ss['Placement Section'],1):
        code = s['Section Code']
        w.add(f'    SELECT "Id" INTO v_skill_id FROM "LanguageSkills" WHERE upper("Code") = {q(s["Language Skill Code"])} AND NOT "IsDeleted";')
        w.add(f'    SELECT "Id" INTO v_cert_section_id FROM "CertificateSections" WHERE "Code" = {q(code)} AND "CertificationLevelId" = v_level_id AND NOT "IsDeleted";')
        w.add(f'    SELECT "Id" INTO v_section_id FROM "MockTestSections" WHERE "MockTestId" = v_test_id AND "CertificationSectionId" = v_cert_section_id AND NOT "IsDeleted" LIMIT 1;')
        w.add('    IF v_section_id IS NULL THEN')
        w.insert_returning('MockTestSections',
            ['Title','SortOrder','MockTestId','SkillId','CertificationSectionId','MaxScore','Instructions','IsDeleted'],
            [q(s['Title']),q(section_index),'v_test_id','v_skill_id','v_cert_section_id','60',q(s.get('Instructions')),'FALSE'],
            'v_section_id')
        w.add('    END IF;')
        p_codes = set()
        for pi,p in enumerate(passages_by_section.get(code,[]),1):
            p_code = p['PassageCode']
            audio_url = w.media(source,p.get('AudioUrl'))
            image_url = w.media(source,p.get('ImageUrl'))
            if p_code in p_codes:
                raise ValueError(f'Duplicate placement passage code {p_code} in {book}')
            p_codes.add(p_code)
            w.add(f'    SELECT "Id" INTO v_passage_id FROM "ContentPassages" WHERE "MockTestSectionId" = v_section_id AND "PassageCode" = {q(p_code)} AND NOT "IsDeleted" LIMIT 1;')
            w.add('    IF v_passage_id IS NULL THEN')
            w.insert_returning('ContentPassages',
                ['PassageIdentity','PassageCode','Title','PassageText','Instructions','AudioUrl','AudioTranscript','ImageUrl','SortOrder','SourceReference','ContentFingerprint','MockTestSectionId','Version','IsArchivedVersion','IsDeleted'],
                [q(stable_uuid('placement-passage:'+source+':'+book+':'+str(p_code)))+'::uuid',q(p_code),q(unpad(p['Title'])),q(p.get('Passage Text')),q(p.get('Instructions')),audio_url,q(p.get('Audio Transcript')),image_url,q(pi),q(p.get('Source Reference')),q(fp(source,book,code,p_code,p.get('Passage Text'))),'v_section_id','1','FALSE','FALSE'],
                'v_passage_id')
            w.add('    END IF;')
            w.add(f'    UPDATE "ContentPassages" SET "Title" = {q(unpad(p["Title"]))}, "SortOrder" = {pi} WHERE "Id" = v_passage_id AND ("Title" <> {q(unpad(p["Title"]))} OR "SortOrder" <> {pi});')
            if audio_url != 'NULL' or image_url != 'NULL':
                w.add(f'    UPDATE "ContentPassages" SET "AudioUrl" = COALESCE("AudioUrl", {audio_url}), "ImageUrl" = COALESCE("ImageUrl", {image_url}) WHERE "Id" = v_passage_id;')
        for qi,question in enumerate(questions_by_section.get(code,[]),1):
            audio_url = w.media(source,question.get('AudioUrl'))
            image_url = w.media(source,question.get('ImageUrl'))
            p_code = question.get('Passage Code')
            if p_code:
                if p_code not in p_codes:
                    raise ValueError(f'Missing placement passage {p_code} in {book}')
                w.add(f'    SELECT "Id" INTO v_passage_id FROM "ContentPassages" WHERE "MockTestSectionId" = v_section_id AND "PassageCode" = {q(p_code)} AND NOT "IsDeleted" LIMIT 1;')
                passage_id = 'v_passage_id'
            else:
                passage_id = 'NULL'
            text = question['Question Text']
            cond = f'"PracticeTestSectionId" = v_section_id AND "SortOrder" = {qi} AND "QuestionText" = {q(text)} AND NOT "IsDeleted" AND NOT "IsArchivedVersion"'
            w.add(f'    SELECT "Id" INTO v_question_id FROM "MockQuestions" WHERE {cond} LIMIT 1;')
            w.add('    IF v_question_id IS NULL THEN')
            w.insert_returning('MockQuestions',
                ['QuestionIdentity','QuestionText','QuestionType','AudioUrl','AudioTranscript','ImageUrl','Explanation','SortOrder','GroupSortOrder','PracticeTestSectionId','QuestionVersion','PassageId','SourceType','SourceReference','ContentFingerprint','IsArchivedVersion','IsDeleted'],
                [q(stable_uuid('placement-question:'+source+':'+book+':'+code+':'+str(qi)))+'::uuid',q(text),q('SingleChoice'),audio_url,q(question.get('Audio Transcript')),image_url,q(question.get('Explanation')),q(qi),'0','v_section_id','1',passage_id,q('ImportExcel'),q(FILES[source]+':'+book),q(fp(source,book,code,qi,text)),'FALSE','FALSE'],
                'v_question_id')
            w.add('    END IF;')
            w.add(f'    UPDATE "MockQuestions" SET "SortOrder" = {qi} WHERE "Id" = v_question_id AND "SortOrder" <> {qi};')
            if audio_url != 'NULL' or image_url != 'NULL':
                w.add(f'    UPDATE "MockQuestions" SET "AudioUrl" = COALESCE("AudioUrl", {audio_url}), "ImageUrl" = COALESCE("ImageUrl", {image_url}) WHERE "Id" = v_question_id;')
            correct = int(question['Correct Option Number'])
            for oi in range(1,5):
                option = question[f'Option {oi}']
                if option is None:
                    if oi == correct:
                        raise ValueError(f'Correct placement option {oi} is empty in {book}')
                    continue
                w.add('    INSERT INTO "MockQuestionOptions" ("OptionText","IsCorrect","SortOrder","PracticeQuestionId","IsDeleted")')
                w.add(f'    SELECT {q(option)}, {q(oi == correct)}, {oi}, v_question_id, FALSE')
                w.add(f'    WHERE NOT EXISTS (SELECT 1 FROM "MockQuestionOptions" WHERE "PracticeQuestionId" = v_question_id AND "SortOrder" = {oi} AND NOT "IsDeleted");')

def validate(cert, topic, practice, placement):
    lesson_map = {}
    new_by_level = defaultdict(list)
    for _,ss in cert:
        for row in ss['Lesson']:
            old = row['Title']
            if old in lesson_map:
                raise ValueError(f'Duplicate original certificate lesson title {old}')
            level = row['Certificate Level Code']
            new = lesson_title(old,level)
            lesson_map[old] = (level,new)
            new_by_level[level].append(new)
    for level,titles in new_by_level.items():
        duplicates = [t for t,n in Counter(titles).items() if n>1]
        if duplicates:
            raise ValueError(f'New lesson title collisions in {level}: {duplicates[:5]}')
    flat = practice['PracticeExercise']
    if any(row['Lesson Title'] not in lesson_map for row in flat):
        raise ValueError('Practice references unknown certificate lesson')
    if any(not 1 <= int(row['Correct Option Number']) <= 4 for row in flat):
        raise ValueError('Practice flat invalid correct option')
    if any(not 1 <= int(row['Correct Option Number']) <= 4 for _,_,ss in placement for row in ss['Placement Question']):
        raise ValueError('Placement invalid correct option')
    for _,_,ss in placement:
        section_codes = {r['Section Code'] for r in ss['Placement Section']}
        if len(section_codes) != len(ss['Placement Section']):
            raise ValueError('Placement duplicate section code')
    return lesson_map

def write_manifest(w):
    path = OUT / 'media_manifest.csv'
    with path.open('w',encoding='utf-8-sig',newline='') as f:
        c = csv.writer(f)
        c.writerow(['Source ZIP','ZIP entry','Size bytes','SHA256','Target path under media base URL'])
        for source, entry in sorted(w.media_paths):
            with ZipFile(ROOT / FILES[source]) as z:
                blob = z.read(entry)
            c.writerow([FILES[source],entry,len(blob),sha256(blob).hexdigest(),SLUG[source]+'/'+entry])
    return path

def main():
    cert, topic, practice, placement = data()
    validate(cert,topic,practice,placement)
    w = Writer()
    preflight(w,cert,placement)
    lesson_map, lesson_counts = lessons_and_content(w,cert,topic)
    practice_counts = practices(w,practice,lesson_map)
    for source,book,ss in placement:
        placement_test(w,source,book,ss)
    w.add("    RAISE NOTICE 'RikiPath content import completed. Review row counts by level and source.';")
    w.add('END;')
    w.add('$rikipath$;')
    w.add('COMMIT;')
    sql = OUT / 'all_content.sql'
    full_sql = '\n'.join(w.lines)+'\n'
    sql.write_text(full_sql,encoding='utf-8')
    text_only = full_sql.replace(
        "    v_media_base text := 'https://REPLACE_WITH_STORAGE_URL/import-media';",
        '    v_media_base text := NULL;')
    text_only = text_only.replace(
        '-- Review media_manifest.csv and upload files before running this script.\n'
        '-- Replace the URL below with the public URL of the upload folder, without a trailing slash.\n'
        '-- SQL does not upload files to object storage.\n',
        '-- This variant imports text and question data without image/audio URLs.\n')
    text_only = text_only.replace(
        "    IF v_media_base LIKE '%REPLACE_WITH_STORAGE_URL%' THEN\n"
        "        RAISE EXCEPTION 'Set v_media_base to the uploaded media folder URL before running.';\n"
        "    END IF;\n", '')
    text_only = re.sub(r"v_media_base \|\| '(?:[^']|'')*'", 'NULL', text_only)
    if 'REPLACE_WITH_STORAGE_URL' in text_only or 'v_media_base ||' in text_only:
        raise ValueError('Text-only SQL still contains a media dependency')
    text_only = (
        '-- TEXT ONLY: image and audio URLs are NULL. Listening and image questions require media before use.\n'
        '-- After uploading media, set v_media_base in all_content.sql and run it again to fill missing URLs.\n'
        + text_only)
    text_sql = OUT / 'all_content_text_only.sql'
    text_sql.write_text(text_only,encoding='utf-8')
    pgadmin_sql = text_only.replace('\nBEGIN;\nDO $rikipath$\n', '\nDO $rikipath$\n', 1)
    if not pgadmin_sql.endswith('$rikipath$;\nCOMMIT;\n'):
        raise ValueError('Unexpected end of text-only SQL')
    pgadmin_sql = pgadmin_sql.removesuffix('COMMIT;\n')
    pgadmin_sql = (
        '-- PGADMIN: run this single DO statement after clearing a failed transaction with ROLLBACK.\n'
        '-- On error, pgAdmin can display the original error without a later 25P02 from COMMIT.\n'
        + pgadmin_sql)
    pgadmin_path = OUT / 'all_content_text_only_pgadmin.sql'
    pgadmin_path.write_text(pgadmin_sql,encoding='utf-8')
    manifest = write_manifest(w)
    if w.missing_media:
        (OUT/'missing_media.csv').write_text('Source,Path\n'+'\n'.join(','.join(map(str,x)) for x in w.missing_media),encoding='utf-8')
    print('SQL:',sql,'bytes',sql.stat().st_size,'lines',len(w.lines))
    print('Text-only SQL:',text_sql,'bytes',text_sql.stat().st_size)
    print('pgAdmin SQL:',pgadmin_path,'bytes',pgadmin_path.stat().st_size)
    print('Media manifest:',manifest,'files',len(w.media_paths),'missing references',len(w.missing_media))
    print('Lesson rows:',dict(lesson_counts),'Practice rows:',dict(practice_counts),'Placement tests:',len(placement))

if __name__ == '__main__':
    main()
