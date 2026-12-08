from collections import Counter, defaultdict
from io import BytesIO
from pathlib import Path
import re
from zipfile import ZipFile

from openpyxl import load_workbook

ROOT = Path(r'C:\Users\huy\Desktop\Capstone')
FILES = {
    'cert_n3_n2': 'RikiPath_N3_N2_Certificate_Lesson_HoanChinh.zip',
    'cert_n5_n4': 'RikiPath_N5_N4_Certificate_Lesson_HoanChinh.zip',
    'practice': 'RikiPath_N5_N2_PracticeExercise_SuaTen.zip',
    'topic_1': 'RikiPath_Topic_Lesson_Phan_01.zip',
    'topic_2': 'RikiPath_Topic_Lesson_Phan_02 (1).zip',
    'placement_n3': 'RikiPath_N3_Placement.zip',
    'placement_n4': 'RikiPath_N4_Placement.zip',
    'placement_n5': 'RikiPath_N5_Placement.zip',
}

def rows(zip_path, workbook, sheet):
    with ZipFile(zip_path) as z:
        wb = load_workbook(BytesIO(z.read(workbook)), read_only=True, data_only=True)
        ws = wb[sheet]
        it = ws.values
        heads = [str(x).strip() for x in next(it)]
        result = [dict(zip(heads, r)) for r in it if any(x is not None for x in r)]
        wb.close()
    return result

def main():
    for kind in ('cert_n3_n2', 'cert_n5_n4'):
        data = rows(ROOT / FILES[kind], 'Certificate Lesson.xlsx', 'Lesson')
        print(kind, 'levels', Counter(x['Certificate Level Code'] for x in data))
        print('all titles', *[(x['Certificate Level Code'], x['Language Skill Code'], x['Title']) for x in data[:8]], sep='\n  ')
        print('title prefixes', Counter(re.sub(r'\d+.*', '', x['Title']) for x in data))
        for level in sorted(set(x['Certificate Level Code'] for x in data)):
            z = [x for x in data if x['Certificate Level Code'] == level]
            print(level, 'sample per skill', [(s, next(x['Title'] for x in z if x['Language Skill Code'] == s)) for s in dict.fromkeys(x['Language Skill Code'] for x in z)])
            mapped = [re.sub(r'^.*?\b(\d+)\s*[-–]\s*', lambda m: 'Bài '+str(int(m.group(1)))+' - ', x['Title'], count=1) for x in z]
            dupes = [(t, n) for t,n in Counter(mapped).items() if n > 1]
            print(level, 'mapped title duplicates', len(dupes), dupes[:8])
    p = ROOT / FILES['practice']
    flat = rows(p, 'PracticeExercise.xlsx', 'PracticeExercise')
    passage = rows(p, 'PracticeExercise.xlsx', 'PracticePassage')
    question = rows(p, 'PracticeExercise.xlsx', 'PracticeQuestion')
    print('practice flat', len(flat), 'unique exercises', len(set(x['Exercise Title'] for x in flat)), 'lessons', len(set(x['Lesson Title'] for x in flat)))
    print('practice title samples', *list(dict.fromkeys((x['Lesson Title'], x['Exercise Title']) for x in flat))[:12], sep='\n  ')
    print('practice passage', len(passage), 'unique exercises', len(set(x['Exercise Title'] for x in passage)))
    print('practice question', len(question), 'unique exercises', len(set(x['Exercise Title'] for x in question)))
    print('practice question sort dupe', [(k,v) for k,v in Counter((x['Exercise Title'], x['Sort Order']) for x in question).items() if v>1][:8])
    print('practice question correct values', Counter(str(x['Correct Options']) for x in question))
    for kind in ('topic_1','topic_2'):
        d = rows(ROOT / FILES[kind], 'Topic Lesson.xlsx', 'Lesson')
        print(kind, 'topics', len(set(x['Topic Title'] for x in d)), 'lessons', len(d), 'title samples', [(x['Topic Title'], x['Title']) for x in d[:5]])
    for kind in ('placement_n5','placement_n4','placement_n3'):
        p = ROOT / FILES[kind]
        with ZipFile(p) as z:
            books = [n for n in z.namelist() if n.endswith('.xlsx')]
            n = defaultdict(int)
            for book in books:
                wb = load_workbook(BytesIO(z.read(book)), read_only=True, data_only=True)
                for sheet in wb:
                    next(sheet.values)
                    n[sheet.title] += sum(1 for r in sheet.values if any(v is not None for v in r)) - 1
                wb.close()
        print(kind, 'books', len(books), dict(n))

if __name__ == '__main__':
    main()
