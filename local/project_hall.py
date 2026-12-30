# SPDX-License-Identifier: MIT
"""Use the project server with our installed equipment lobby, in this process only."""
import os
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile
import threading
import xml.etree.ElementTree as ET

import room as trained


DISARM_BUNDLE='7f8ae4f09411770b4533bb0491aec3fd'
SMOKE_FILES=frozenset(('weapon/smoke', 'weapon/smoke$2', 'sound/weapon/smoke'))
# Local, read-only additions to the small room cache, including both model variants.
ROOM_FILES=(
    ('moveprefab/disarm', DISARM_BUNDLE, 100909),
    ('player/liandaomonther', '87e2e205600831995cc7e0c5c8e31609', 751998),
    ('player/liandaomonther$2', 'fc37968ade6fdea15a1c100e60f73b75', 131374),
    ('weapon/liandaomonther', 'f010f0779fae67992a128e4cbce670a1', 1741128),
    ('weapon/liandaomonther$2', '67e171d2d060690ea56551d47aa3483a', 235093),
    ('playeranim/liandaomonther', 'd09dd9d8c288198bca78bd2c18012090', 258843),
    ('ui/halfloadedres/pvpplayerstate/liandaomonther', '9fc51f3ce2f7bc58c2c56bb1ecb9436e', 18478),
)


# The reduced cache does not contain the personal-kill animations. Resolve
# only assets requested by the running client, against its existing manifest.
# No unpacking, network fetch, new manifest entries or files in the cache.
def feedback_index(source):
    result={}
    for entry in ET.fromstring(source.manifest()):
        name=entry.get('name','')
        if name not in SMOKE_FILES and not re.fullmatch(r'ui/selfkill_[a-z0-9_-]+|(?:player|playeranim|weapon|sound/weapon|ui/halfloadedres/pvpplayerstate)/howitzer(?:woman)?(?:\$2)?|effect/biomode|effect/halfloadeffect/event_98|effectprefab/(?:explosion|tail)|ui/common',name):
            continue
        digest=entry.get('md5','')
        size=int(entry.get('size','0'))
        if re.fullmatch('[0-9a-f]{32}',digest) and 0<size<=16*1024*1024:
            result[digest]=(name,size)
    return result


def feedback_read(source, item, digest):
    name,size=item
    kind=name.split('/',1)[0]
    base=trained.ROOT/'bulk'/kind
    local=source.folder/'battle'/(digest+'.bundle')
    fallback=base/(name.replace('/','_')+'_'+digest+'.bundle')
    for origin,p in [('room',local),('local',fallback)]:
        try:
            if p.is_symlink() or p.resolve().parent!=p.parent.resolve() or p.stat().st_size!=size:
                continue
            with p.open('rb') as f:
                data=f.read(size+1)
            if len(data)==size and hashlib.md5(data).hexdigest()==digest:
                return data,origin
        except OSError:
            continue
    raise FileNotFoundError(name)


def battle_source(host, report=None, *, check_smoke=False):
    from unity_room import BattleFiles

    source=BattleFiles(host.base/'resources')
    verified={}
    for name,digest,size in ROOM_FILES:
        local=source.folder/'battle'/(digest+'.bundle')
        fallback=trained.ROOT/'bulk'/name.split('/')[0]/(name.replace('/','_')+'_'+digest+'.bundle')
        for path in (local,fallback):
            try:
                if path.stat().st_size!=size:
                    continue
                data=path.read_bytes()
            except OSError:
                continue
            if len(data)==size and hashlib.md5(data).hexdigest()==digest:
                verified[digest]=data
                break
        else:
            if not name.startswith('ui/'):
                raise ValueError('缺少本地战斗资源 '+name+'，或资源校验不通过。')

    feedback=feedback_index(source)
    if check_smoke:
        entries={item[0]:(digest,item) for digest,item in feedback.items() if item[0] in SMOKE_FILES}
        for name in sorted(SMOKE_FILES):
            try:
                digest,item=entries[name]
                feedback_read(source,item,digest)
            except (KeyError,OSError) as exc:
                raise ValueError('烟雾弹资源缺失或校验失败 '+name) from exc
    class LocalSkillFiles(BattleFiles):
        def read(self, digest):
            if digest in verified:
                return verified[digest]
            if digest not in feedback:
                return super().read(digest)
            item=feedback[digest]
            try:
                data,origin=feedback_read(source,item,digest)
            except OSError:
                if report: report(item[0],'missing')
                raise
            if report: report(item[0],origin)
            return data

    return LocalSkillFiles(source.folder)


def attach(lab, live):
    import local_room
    host = lab.host
    if not (isinstance(host, local_room.LocalRoom) and host is lab.player.host
            and Path(os.environ['D31_COMPONENT_ROOT']).samefile(Path.cwd())
            and Path(os.environ['D31_LOCAL_HOST']).samefile(trained.HOST)
            and os.environ['D31_LOCAL_MODEL'] == trained.POLICY
            and trained.matches(trained.HOST, 'sha256')):
        raise ValueError('自制大厅和训练房间版本不一致。')
    local_room.SERVER = trained.HOST
    folder = Path(os.environ['D31_PROJECT_HALL'])
    log = folder / '最近训练房间.log'
    old_progress = host._progress
    old_close = host.close
    old_start = host.start
    start_player = lab.player.start
    monitor = None
    effect_ready = threading.Event()
    signature = trained.SIGNATURE.encode('ascii')

    def play(source=None,root=None):
        def asset_event(name, origin):
            try:
                with (folder/'本局图标.log').open('ab',buffering=0) as output:
                    output.write(('D31_ASSET '+name+' source='+origin+'\n').encode('ascii'))
            except OSError:
                pass
        if source is None:
            if live:
                try: (folder/'本局图标.log').write_bytes(b'D31_ASSET local-room\n')
                except OSError: pass
            source=battle_source(host,asset_event if live else None,
                                 check_smoke=lab.uses_smoke())
        pid=start_player(source=source,root=root)
        if (live and host.active and lab.verified_game==host.game_id
                and lab.player.proc is not None and lab.player.proc.pid==pid
                and host.folder is not None):
            # The managed room already owns this temporary folder. No PID discovery.
            try:
                ticket=Path(host.folder.name)/'match-hud.tmp'
                ticket.write_text(str(host.proc.pid)+' '+str(pid),encoding='ascii')
                ticket.replace(ticket.with_name('match-hud.pid'))
            except (OSError,AttributeError) as exc:
                # A display failure must not stop a running game.
                try:
                    with log.open('ab',buffering=0) as output:
                        output.write(('D31_HUD ticket-error '+type(exc).__name__+'\n').encode('ascii'))
                except OSError:
                    pass
        return pid

    lab.player.start=play

    def report(stage, keep=False):
        if live and not keep:
            trained.status(log, stage)

    def close():
        nonlocal monitor
        if monitor:
            stop, thread = monitor
            stop.set()
            effect_ready.set()
            thread.join(timeout=2)
            monitor = None
        old_close()

    def start(info, gear):
        if not trained.target(info) or info.get('ruleValue') != 5:
            raise ValueError('训练房间需要普通变异战、死亡沙漠、16 人和 5 回合。')
        if not trained.matches(trained.HOST,'sha256'):
            raise ValueError('训练服务端变更，已取消开局。')
        lab.verified_game = None
        lab.bot_status = ''
        if not live:
            return old_start(info, gear)
        previous=os.environ.get('D31_MATCH_HUD')
        try:
            os.environ['D31_MATCH_HUD']='local-16'
            return old_start(info, gear)
        finally:
            if previous is None:
                os.environ.pop('D31_MATCH_HUD',None)
            else:
                os.environ['D31_MATCH_HUD']=previous

    def watch(proc):
        nonlocal monitor
        archive=trained.ShotArchive(folder) if live else None
        # LocalRoom.start already checks the loadout against the lobby. The
        # project host reports its bag and its two listener addresses separately.
        tcp = udp = bag = None
        boxes = bags = mode = armory = False
        try:
            cfg = Path(next(str(arg)[10:] for arg in proc.args if str(arg).startswith('--loadout=')))
            data = cfg.read_text('ascii')
            expected = int(data.splitlines()[0].split()[-1])
            fields = dict(re.findall(r'(?m)^# (humanAvatar|mutantAvatar|limitNumber) (\d+)$', data))
            with proc.stdout as stdout, (log.open('wb', buffering=0) if live else tempfile.TemporaryFile()) as output:
                for line in stdout:
                    raw = line.strip()
                    old_progress(line)
                    if any(tag in raw for tag in (b'D31_', b'BIO_DOWN ', b'BIO6_AMMO ', b'bio result round=', b'BOT_POOL ', b'BOT_GEAR ')):
                        output.write(raw+b'\n')
                        if archive is not None:
                            archive.add(raw)
                        if live and (b'D31_ORB ' in raw or b'D31_KILL ' in raw):
                            effect_ready.set()
                    if host.info is None:
                        if raw.endswith(signature):
                            lab.verified_game = host.game_id
                        if b'D31_ARMORY primary=146 secondary=39 melee=40 throwable=21 files=' in raw:
                            armory = True
                        if b'room error ' in raw or b'local room bind error' in raw:
                            host.error = '训练房间初始化失败，请检查地图、角色和配装。'
                        if b'BIO6_AMMO map=31 count=8 radius=50 refresh=25000' in raw:
                            boxes = True
                        if b'BATTLE_BAGS current=' in raw and b' extra=5' in raw:
                            bags = True
                        if b'bio rules: mode=6 players=16 rounds=5 ' in raw:
                            mode = True
                        match = re.search(rb'room bio map31 bag=([1-6]) .* mode=6$', raw)
                        if match:
                            bag = int(match[1])
                            host.inventory = raw.split(b'room bio ',1)[1].decode('ascii','replace')
                        addr = re.search(rb'(TCP|UDP) listening on 127\.0\.0\.1:(\d+)$', raw)
                        if addr:
                            if addr[1] == b'TCP':
                                tcp = int(addr[2])
                            else:
                                udp = int(addr[2])
                        if tcp and udp:
                            if not (lab.verified_game == host.game_id and mode and bags and boxes and armory and bag == expected):
                                host.error = '训练房间、武器资源、弹药或配装校验未通过。'
                                host._ready.set()
                                continue
                            host.info = (tcp, udp, 6, 31, bag, int(fields['humanAvatar']),
                                         int(fields['mutantAvatar']), int(fields['limitNumber']))
                            host._ready.set()
                    if host.connected and (b'D31_START ' in raw or b'D31_AI ' in raw):
                        host.player_ready = True
                    if live and host.player_ready and not monitor and lab.player.proc is not None:
                        monitor = trained.watch(proc, lab.player.proc, log,
                                                dict(raceType=6, sceneId=31, limitNumber=16), lambda msg: None,
                                                wake=effect_ready)
                    if b'D31_AI ' in raw:
                        summary = trained.summary(raw)
                        if summary:
                            lab.bot_status = 'U5400 · '+summary.splitlines()[0]
        except (ValueError, OSError, KeyError, StopIteration, IndexError) as error:
            host.error = '自制大厅读取房间失败 '+str(error)[:96]
        finally:
            if archive is not None:
                archive.close()
            host._ready.set()

    host._watch = watch
    host.close = close
    host.start = start
    lab.bot_report = report


def check_open(lab):
    try:
        lab.action(0, 'openRoom')
        host = lab.host
        battle_source(host,check_smoke=True)
        if not (host.active and lab.player.proc is None and lab.verified_game == host.game_id
                and Path(host.proc.args[0]).samefile(trained.HOST)):
            raise ValueError('未确认自制大厅与训练服务端的连接。')
        print('HOST_OK',trained.HOST.name,'U5400 bags=6 boxes=8 weapons=246 player=off')
    finally:
        lab.host.close()
