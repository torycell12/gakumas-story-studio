"""Save a local source checkpoint and retain at most three dev/* branch refs."""
import argparse
import hashlib
from datetime import datetime, timezone
from pathlib import Path
import subprocess

ROOT=Path(__file__).resolve().parents[1]
FONT_DIR=Path('unity/CreatorPlayer/Assets/Resources/DialogueFonts')
# Exact OFL releases listed in THIRD_PARTY_NOTICES.md.
REVIEWED_LARGE_FILES={
    FONT_DIR/'LXGWWenKai-Regular.ttf':'2d73eea94ad808999d90c0000c239a84a33b09d4bc6ab6c5b8bbf1eda8a7fc8b',
    FONT_DIR/'NotoSansCJKsc-Regular.otf':'2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b',
    FONT_DIR/'NotoSerifCJKsc-Regular.otf':'2a2eae2628df83556c54018c41e20fa532c1b862c5256ae8b3f23feb918d12ca',
}

def git(*args):
    return subprocess.check_output(['git',*args],cwd=ROOT,text=True,encoding='utf-8').strip()

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--message',required=True)
    parser.add_argument('--staged',action='store_true',help='Checkpoint only explicitly staged task files')
    args=parser.parse_args()
    if git('rev-parse','--show-toplevel').replace('\\','/').lower()!=ROOT.as_posix().lower():
        raise SystemExit('Run inside the dedicated source repository')
    files=git('ls-files','--cached','--others','--exclude-standard','-z').split('\0')
    forbidden={'build','dist','runtime','node_modules','Library','.venv','user-library'}
    for name in filter(None,files):
        p=Path(name)
        if p.parts[0] in {'build','dist','runtime'} or any(x in forbidden-{'runtime'} for x in p.parts):
            raise SystemExit('Generated/user data must not enter source history: '+name)
        if (ROOT/p).is_file() and (ROOT/p).stat().st_size>10*1024**2:
            if p in REVIEWED_LARGE_FILES:
                with (ROOT/p).open('rb') as asset:
                    if hashlib.file_digest(asset,'sha256').hexdigest()==REVIEWED_LARGE_FILES[p]:
                        continue
            raise SystemExit('Review large file before checkpoint: '+name)
    if not args.staged:
        git('add','--all')
    if git('diff','--cached','--name-only'):
        git('commit','--quiet','-m',args.message)
    revision=git('rev-parse','HEAD')
    branch='dev/'+datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
    git('branch',branch,revision)
    current=git('branch','--show-current')
    refs=[]
    for line in git('for-each-ref','--format=%(committerdate:unix) %(refname:short)','refs/heads/dev/').splitlines():
        stamp,name=line.split(' ',1);refs.append((int(stamp),name))
    refs.sort(reverse=True)
    keep={branch}
    if current.startswith('dev/'):keep.add(current)
    for _,name in refs:
        if len(keep)<3:keep.add(name)
    for _,name in refs:
        if name not in keep:git('branch','-D',name)
    print(revision)
    print('Retained source checkpoints: '+', '.join(sorted(keep)))

if __name__=='__main__':main()
