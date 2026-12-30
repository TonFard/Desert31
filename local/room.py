# SPDX-License-Identifier: MIT
"""Local channel integration. No launcher, account, downloads or game assets here."""
from pathlib import Path
import hashlib
import os
import re
import subprocess
import tempfile
import threading
import time

HOST = Path(os.environ['D31_LOCAL_HOST'])
ROOT = HOST.parent.parent
HERE = ROOT/'tools'/'desert31_runtime'
NOTICES = HERE/'Desert31.Notices.exe'
ICONS = ROOT/'work'/'kill_icons'
STATUS = Path(os.environ['D31_PROJECT_HALL'])/'本局人机.txt'
POLICY = '6325b6348c1e4707bc743a6adb7eb0083b37cfd4cb7434075f365d15372e5c78'
SIGNATURE = ('D31_READY host=OfflineLobby model=U5400 sha256='+POLICY+
             ' mode=6 map=31 players=16 tick=20 interval=500 controller=local-v3')
KILL = re.compile(rb'\d\d:\d\d:\d\d\.\d{3} +D31_KILL round=([1-9]\d{0,3}) total=([1-9]\d{0,6}) '
                  rb'streak=([1-9]\d{0,5}) cause=(shot|knife|stab|grenade|blast|infect|hero) head=([01]) '
                  rb'gun=(\w{1,64})(?: award=(rear|quick|multi|-))?')
STATS = re.compile(rb'\d\d:\d\d:\d\d\.\d{3} +D31_AI model=U5400 ((?:\w+=\w+ *)+)')
ORB = re.compile(rb'\d\d:\d\d:\d\d\.\d{3} +D31_ORB id=(\d{1,9}) phase=(fly|hit|end) x=(\d{1,5}) y=(\d{1,5}) r=(\d{1,5})')
SHOT = re.compile(rb'\d\d:\d\d:\d\d\.\d{3} +D31_SHOT round=(\d+) t=(\d+) cmd=(-?\d+) gun=([\w.-]+) '
                  rb'target=(\d+) zone=(-?\d+) hp=(\d+) after=(\d+) wall=([01]) rt=(-?\d+)'
                  rb'(?: id=(\d+) result=(\w+) shields=(\d+),(\d+) pellets=(\d+),(\d+)(?: \w+=[!-~]+)*)?')
HIDDEN = getattr(subprocess, 'CREATE_NO_WINDOW', 0)

def orb_message(line, pid):
    m=ORB.fullmatch(line)
    if not m or not 0 < pid <= 2147483647:
        return None
    return b'ORB %d '%pid + b' '.join(m.groups()) + b'\n'

class ShotArchive:
    """Keep a separate, bounded history even when the next room truncates its log."""
    def __init__(self,folder):
        self.folder=folder/'射击记录'
        self.headers=[]
        self.file=None
        self.disabled=False
        self.next_flush=0

    def add(self,line):
        if self.disabled:
            return
        event=line.split(None,2)
        if len(event)<3 or event[1] not in (b'D31_READY', b'D31_START', b'D31_MOTHER', b'D31_INPUT', b'D31_SHOT', b'D31_SHELL'):
            return
        if self.file is None and event[1] not in (b'D31_SHOT', b'D31_INPUT'):
            if len(self.headers)<64:
                self.headers.append(line)
            return
        try:
            if self.file is None:
                self.folder.mkdir(exist_ok=True)
                name=time.strftime('shots-%Y%m%d-%H%M%S')+'-%09d-%d.log'%(time.time_ns()%1000000000,os.getpid())
                self.file=(self.folder/name).open('xb')
                for header in self.headers:
                    self.file.write(header+b'\n')
                # Prune only files created by this writer, never personal logs.
                try:
                    older=sorted(p for p in self.folder.glob('shots-*.log')
                                 if re.fullmatch(r'shots-\d{8}-\d{6}-\d{9}-\d+\.log',p.name) and p.name<name)
                    for path in older[:-11]:
                        path.unlink(missing_ok=True)
                except OSError:
                    pass
            self.file.write(line+b'\n')
            if time.monotonic()>=self.next_flush:
                self.file.flush()
                self.next_flush=time.monotonic()+.5
        except OSError:
            self.close()

    def close(self):
        self.disabled=True
        if self.file:
            try: self.file.close()
            except OSError: pass

class ShotReport:
    def __init__(self, folder):
        self.path=folder/'本局扫射.txt'
        self.runs=[]
        self.next_save=0
        self.changed=False

    def add(self,line):
        match=SHOT.fullmatch(line)
        if not match:
            return
        rnd,t,cmd,gun,target,zone,before,after,wall,rt,serial,result,shield0,shield1,landed,pellets=match.groups()
        t=int(t)
        if (not self.runs or self.runs[-1]['key']!=(rnd,gun)
                or not 0 <= t-self.runs[-1]['last'] <= 500):
            self.runs.append(dict(key=(rnd,gun),start=t,shots=0,hits=0,head=0,damage=0,
                                  zero=[],blocked=0,landed=0,pellets=0))
        row=self.runs[-1]
        row['last']=t
        # Dual fire can share the same command and timestamp. Older logs had no id.
        key=serial if serial is not None else (cmd,t)
        if row.get('shot')!=key:
            row['shot']=key
            row['shots']+=1
            row['pellets']+=int(pellets or 0)
            row['hit']=row['critical']=row['paid']=row['shield']=False
        if int(target):
            row['landed']+=int(landed or 0)
            if not row['hit']:
                row['hits']+=1
                row['hit']=True
                row['zero'].append(('id '+serial.decode('ascii')) if serial else 'cmd '+cmd.decode('ascii'))
            if result==b'shield' and int(shield0)>int(shield1) and not row['shield']:
                row['blocked']+=1
                row['shield']=True
            if zone==b'1' and not row['critical']:
                row['head']+=1
                row['critical']=True
            amount=max(0,int(before)-int(after))
            row['damage']+=amount
            if amount and not row['paid']:
                row['zero'].pop()
                row['paid']=True
        self.changed=True

    def save(self,force=False):
        if not self.changed or not force and time.monotonic()<self.next_save:
            return
        self.next_save=time.monotonic()+.75
        lines=['死亡沙漠  /  本局扫射    '+time.strftime('%Y-%m-%d %H:%M:%S'),
               '只统计战斗阶段本人实际出弹。双持同帧分开计，霰弹一发计一次，多个目标合计扣血。换枪或间隔超过 0.5 秒另起一段。',
               '挡盾表示至少一个目标消耗了护盾。零扣血表示命中但所有目标都没掉血。两列可能重叠。',
               '括号内为零扣血的发射编号或旧版指令号。可在「射击记录」或「最近训练房间.log」查找。按住扳机等待冷却不算落空。',
               '', '回合    起止秒数    武器    开火    命中    落空    爆头    实扣血    挡盾    零扣血    弹丸命中/总数']
        for row in reversed(self.runs):
            rnd,gun=row['key']
            suffix='  ('+', '.join(row['zero'])+')' if row['zero'] else ''
            ratio='%d/%d'%(row['landed'],row['pellets']) if row['pellets'] else '—'
            lines.append('%d    %.2f–%.2f    %s    %d    %d    %d    %d    %d    %d    %d    %s%s'%(
                int(rnd),row['start']/1000,row['last']/1000,gun.decode('ascii'),row['shots'],
                row['hits'],row['shots']-row['hits'],row['head'],row['damage'],row['blocked'],len(row['zero']),ratio,suffix))
        if not self.runs:
            lines.append('等待首次开火。')
        tmp=None
        try:
            with tempfile.NamedTemporaryFile('w',dir=self.path.parent,encoding='utf-8-sig',delete=False) as f:
                tmp=Path(f.name)
                f.write('\n'.join(lines)+'\n')
            os.replace(tmp,self.path)
            self.changed=False
        except OSError:
            if tmp:
                try: tmp.unlink(missing_ok=True)
                except OSError: pass

def target(room):
    return (room.get('raceType'),room.get('sceneId'),room.get('limitNumber')) == (6,31,16)

def matches(path, key):
    try:
        pins = {'sha256': os.environ['D31_HOST_HASH'],
                'notices': "fc184cb541d4c75c4778b74927ae2f275fb782f727264e811925a2863ad34f54"}
        with path.open('rb') as f:
            return pins[key] == hashlib.file_digest(f, 'sha256').hexdigest()
    except (OSError, KeyError, ValueError):
        return False


def message(line, pid, seen):
    m = KILL.fullmatch(line)
    if not m or not 0 < pid <= 2147483647:
        return None
    round_id,total,streak,cause,head,gun,award=m.groups()
    if (round_id,total) in seen or (head==b'1' and cause not in (b'knife', b'stab', b'shot')):
        return None
    seen.add((round_id,total))
    # Confirmation is action-specific. A gold weapon or a headshot alone never qualifies.
    confirmed = ((award==b'rear' and cause==b'knife' and gun in
                  (b'double_scythe',b'nunchaku',b'axe_g',b'double_fangs_g',b'nbr_knife_g',b'shovel_g'))
                 or (award==b'quick' and cause==b'shot' and gun==b'awm_hero')
                 or (award==b'multi' and cause==b'shot' and gun==b'm96_shadow'))
    return b'MEDAL %d %s %s %s %s'%(pid,streak,cause,head,gun)+(b' 1' if confirmed else b'')+b'\n'

def summary(line):
    m=STATS.fullmatch(line)
    if not m:
        return None
    values=dict(item.split('=',1) for item in m[1].decode('ascii').split())
    try:
        masks={'seats','ladder','humanLadder','humanZ1450'}
        v={k:int(x,16 if k in masks else 10) for k,x in values.items()}
        valid=(v['seats']==0xFFFE and v['applied']==v['human']+v['mutant']+v['hero']
               and v['first']==1000 and v['rejected']==0 and v['applied']>=15)
        return ('第%d回合   %.1f秒   %s\n'
                '已执行 %d 次决策，人类 %d，变异体 %d，英雄 %d。拒绝 %d 次。\n'
                '本回合有 %d 个电脑席实际进入爬梯状态，其中 %d 个席位曾以人类身份爬梯。'
                %(v['round'],v['t']/1000,
                  '15 个电脑席均已使用模型，真人席保留' if valid else '本回合推理校验异常',
                  v['applied'],v['human'],v['mutant'],v['hero'],v['rejected'],
                  v['ladder'].bit_count(),v['humanLadder'].bit_count()))
    except (ValueError,KeyError,OverflowError):
        return None

def status(logfile, text, trained=True):
    stamp=time.strftime('%Y-%m-%d %H:%M:%S')
    prefix=('死亡沙漠 · 变异战 · U5400\n'+HOST.name+'\n'+
            '模型 SHA-256   '+POLICY+'\n' if trained else '常规房间\n')
    tmp=None
    try:
        with tempfile.NamedTemporaryFile('w',dir=STATUS.parent,encoding='utf-8-sig',delete=False) as f:
            tmp=Path(f.name)
            f.write(stamp+'\n'+prefix+text+'\n日志文件   '+str(logfile)+'\n')
        os.replace(tmp, STATUS)
    except OSError:
        if tmp:
            try: tmp.unlink(missing_ok=True)
            except OSError: pass

def lines(stream, pending):
    while True:
        data=stream.read(65536)
        if not data: return
        for part in data.splitlines(keepends=True):
            if len(pending)<1024:
                pending.extend(part[:1024-len(pending)])
            if part.endswith(b'\n'):
                if len(pending)<1024:
                    yield bytes(pending).rstrip(b'\r\n')
                pending.clear()

def _monitor(server, client, logfile, log, stopped, wake=None):
    # Independent of client.wait(): a missing PNG, closed pipe or unreadable log
    # must never make the channel stop a live battle.
    helper=None
    seen=set()
    pending=bytearray()
    shots=ShotReport(logfile.parent) if logfile.name=='最近训练房间.log' else None
    last='主机和权重已通过校验，等待本局第一批决策。'
    finish='对局结束，以下为最近一次记录。'
    status(logfile,last)
    try:
        # Keep display diagnostics separate from the server's append-only log.
        # Failure to open diagnostics must not prevent the effects from starting.
        try:
            diag=(logfile.parent/'本局提示.log').open('wb',buffering=0)
        except OSError:
            diag=None
        try:
            if matches(NOTICES, 'notices'):
                helper=subprocess.Popen([str(NOTICES),str(ICONS) if ICONS.is_dir() else '--effects-only'],cwd=HERE,stdin=subprocess.PIPE,
                    stdout=subprocess.DEVNULL,stderr=diag or subprocess.DEVNULL,creationflags=HIDDEN,bufsize=0)
            elif diag:
                diag.write(b'NOTICE helper-check-failed\n')
        except OSError:
            if diag:
                try: diag.write(b'NOTICE helper-launch-failed\n')
                except OSError: pass
        finally:
            if diag: diag.close()
        if not helper: log('本机缠绕球及击杀提示不可用，保留游戏自带提示。')
        with logfile.open('rb',buffering=0) as src:
            while True:
                # Clear before draining. A write racing with the read wakes the
                # next iteration even if it arrived just before wait().
                if wake is not None: wake.clear()
                for line in lines(src,pending):
                    if b'D31_AI ' in line:
                        report=summary(line)
                        if report:
                            last=report
                            status(logfile,report)
                    if shots and b'D31_SHOT ' in line:
                        shots.add(line)
                    if (b'D31_KILL ' in line or b'D31_ORB ' in line) and helper and helper.poll() is None:
                        packet=(orb_message(line,client.pid) if b'D31_ORB ' in line
                                else message(line, client.pid, seen))
                        if packet:
                            try: helper.stdin.write(packet)
                            except OSError: pass
                if shots:
                    shots.save()
                if stopped.is_set() or client.poll() is not None:
                    break
                if server.poll() is not None:
                    finish='本局服务端已退出，以下为最近一次记录。'
                    break
                if wake is None: stopped.wait(.015 if shots else .02)
                else: wake.wait(.05)
    except OSError:
        finish='本局日志读取中断，无法继续确认推理状态。以下为最近一次记录。'
        log('本局附加提示无法读取日志，对局继续运行。')
    finally:
        if shots:
            shots.save(force=True)
        if helper:
            try: helper.stdin.close()
            except OSError: pass
            try: helper.wait(timeout=1.5)
            except (OSError,subprocess.TimeoutExpired): pass
        status(logfile,finish+'\n'+last)

def watch(server,client,logfile,room,log,wake=None):
    if not logfile or not room: return None
    if not target(room):
        status(logfile,'此房间使用常规人机。训练人机房间为变异战、死亡沙漠、16 人。',False)
        return None
    stop=threading.Event()
    thread=threading.Thread(target=_monitor,args=(server,client,logfile,log,stop,wake),daemon=True)
    thread.start()
    return stop,thread
