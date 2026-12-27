# SPDX-License-Identifier: MIT
"""Local lobby adapter. Only the temporary offline profile belongs to this process."""
import json
import os
import sys
import tempfile
from collections import Counter
from pathlib import Path

BASE = Path.cwd()
sys.path.insert(0, str(BASE))
import armory_lab
import lobby_inventory as inventory
import lobby_rooms
import lobby_shop
import arsenal

CELLS = inventory.SLOTS + inventory.BOMBS
WIDTH = len(CELLS)
BAGS = 6
# The editor keeps independent categories. The room stores throwables contiguously
# from bom1, so a flash-only bag must still put its first throwable in bom1.
THROWN = {7: 3, 9: 4, 8: 5}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def column_of(row):
    require(row is not None, '没有对应的本地武器')
    kind, sub = row['type'], row['subType']
    if kind == 4:
        require(sub in THROWN, '未知的投掷物类别')
        return THROWN[sub]
    require(kind in (1, 2, 3), '未知的武器类别')
    return kind - 1


def unpack_bag(inv, catalog, bag):
    result = ['-'] * WIDTH
    for i, key in enumerate(CELLS):
        item = inv.bags[bag].get(key)
        if item:
            code = item['code_name']
            col = column_of(catalog.get(code))
            require((col == i or min(i, col) >= 3) and result[col] == '-',
                    '背包位置错误或投掷物类别重复')
            result[col] = code
    return result


def packed_bag(weapons):
    thrown = [code for code in weapons[3:] if code != '-']
    return weapons[:3] + thrown + ['-'] * (WIDTH - 3 - len(thrown))


def setup(lab, data):
    selected, human, mutant, *codes = data.split(',')
    selected, human, mutant = int(selected), int(human), int(mutant)
    require(0 <= selected < BAGS and 1 <= human <= 20 and 2001 <= mutant <= 2005 and
            len(codes) == WIDTH * BAGS, '背包或角色编号无效')
    table = lab.save.t
    catalog = table['by_code']
    require(len(catalog) == 245 and set(arsenal.PROPS) == set(lobby_rooms.BIO_ITEMS),
            '请检查装备和道具表')
    wanted = {}
    for bag in range(BAGS):
        logical = codes[WIDTH * bag:WIDTH * (bag + 1)]
        for column, code in enumerate(logical):
            if code != '-':
                require(column_of(catalog.get(code)) == column, '装配位置错误或投掷物同类重复')
        for slot, code in zip(CELLS, packed_bag(logical)):
            if code != '-':
                wanted[bag, slot] = code

    # No real account or existing save is read. Each bag may reuse a weapon.
    with inventory.transaction(lab.save.path, True) as db:
        # Only the temporary profile is changed. The old launcher starts it with one cell.
        uid = inventory.profile(db)['user_id']
        raw = json.loads(db.execute('SELECT raw_json FROM player WHERE user_id=?', (uid,)).fetchone()[0])
        if raw.get('boomCnt') != len(inventory.BOMBS):
            raw['boomCnt'] = len(inventory.BOMBS)
            db.execute('UPDATE player SET raw_json=? WHERE user_id=?', (json.dumps(raw), uid))
        inv = inventory.Inventory(db, table)
        require(inv.player['boomCnt'] == 3 and len(inv.bags) == BAGS, '背包栏位不匹配')
        for sid, (bag, slot) in list(inv.positions.items()):
            inv.unequip(db, bag, sid)
        owned = arsenal.owned(db, uid)

        def award(kind, tid):
            return lobby_shop.grant(db, uid, kind, tid, 1, 0,
                                    *lobby_shop.item_details(table, kind, tid))

        for kind, ids in [(1, table['shop_weapon']), (2, table['shop_avatar']), (3, arsenal.PROPS)]:
            for tid in ids:
                if owned.get((kind, tid)) != 0:
                    award(kind, tid)
        inv = inventory.Inventory(db, table)
        ids = {}
        for sid, row in inv.items.items():
            if row['item_type'] == 1:
                ids.setdefault(row['code_name'], []).append(sid)
        require(set(ids) == set(catalog), '武器目录不完整')
        for code, copies in ids.items():
            row = inv.items[copies[0]]
            require(row['slot'] == CELLS[catalog[code]['type']-1] and
                    inventory.slot_from_type(row['wt']) == row['slot'] and not row.get('blocked'),
                    '战斗分类不匹配 ' + code)
        planned = {}
        for position, code in wanted.items():
            sid = ids[code].pop() if ids[code] else award(1, catalog[code]['id'])
            planned[position] = sid
        # equip() uses a snapshot to locate the next free bomb cell. Refresh
        # between layers so multiple throws never overwrite the first one.
        for i in range(len(inventory.BOMBS)):
            layer = [(bag, slot, sid) for (bag, slot), sid in planned.items()
                     if max(0, CELLS.index(slot) - 3) == i]
            if not layer:
                continue
            inv = inventory.Inventory(db, table)
            for bag, slot, sid in layer:
                base = inventory.BOMBS[0] if slot in inventory.BOMBS else slot
                require(inv.items[sid]['slot'] == base, '拒绝装入错误位置')
                inv.equip(db, bag, sid)
        actual = inventory.Inventory(db, table)
        require({p: actual.items[s]['code_name'] for s, p in actual.positions.items()} == wanted,
                '背包回读与选择不符')

    for action, number in [('select_bag', selected), ('equip', human), ('equip_mutant', mutant)]:
        lab.v = lab.save.view(action, number, 0, lab.v['rev'])
    require(lab.v['selectedBag'] == selected and lab.v['mutantId'] == mutant and
            lab.v['current'] == table['shop_avatar'][human]['name'], '角色或背包回读不符')
    expected = codes[WIDTH * selected:WIDTH * (selected + 1)]
    if expected[2] == '-':
        expected[2] = 'dagger'
    return selected, human, mutant, expected


def snapshot(lab):
    """Read the actual six bags, including empty slots, in the editor's order."""
    with inventory.transaction(lab.save.path) as db:
        inv = inventory.Inventory(db, lab.save.t)
        codes = [c for b in range(BAGS) for c in unpack_bag(inv, lab.save.t['by_code'], b)]
        return ','.join([str(inv.selected), str(arsenal.avatar(db, inv.uid)), str(arsenal.mutant(db, inv.uid))] + codes)


def exchange(event, config):
    # Only the parent Desert31 window is on the other end of these two pipes.
    print(event, config, flush=True)
    if event == 'EDIT':
        reply = sys.stdin.buffer.readline(1024)
        require(reply.endswith(b'\n'), '未收到仓库的返回信息')
        return reply.decode('ascii').strip()


class LocalHall(armory_lab.Lab):
    """Use the installed project's own lobby, including its graphical warehouse."""
    notify = None
    score = ''

    def panel(self):
        data = super().panel()
        data['pools'] = {}  # Hide the old draw buttons in this local profile.
        return data

    def storage(self):
        # The old list treats copies in other bags as movable items. Show one
        # row per weapon and indicate only what is equipped in the selected bag.
        source = self.v['warehouse']
        rows = {}
        for row in source:
            key = row['kind'], row['itemId']
            if 'bag' in row and row['bag'] != self.v['selectedBag']:
                row = {k: v for k, v in row.items() if k not in ('bag', 'slot')}
            if key not in rows or 'bag' in row:
                rows[key] = row
        self.v['warehouse'] = list(rows.values())
        try:
            if not self.notice:
                self.notice = {1: '245 件武器', 2: '20 名人类', 3: '8 种道具', 4: '5 种变异体'}[self.filter] + ' · 全部开放'
            super().storage()
            self.button(785, 78, 158, 28, '搜索武器 / 配装', 'searchGear', True)
        finally:
            self.v['warehouse'] = source

    def button(self, x, y, w, h, label, action, gold=False):
        if action in ('mode14', 'start') or (action.startswith('map') and action != 'map31'):
            return
        super().button(x, y, w, h, label, action, gold)

    def gear_label(self):
        bag = self.v['bagView'][self.v['selectedBag']]
        thrown = [bag[k]['name'] for k in ('cellBoom1', 'cellBoom2', 'cellBoom3') if bag[k]]
        return super().gear_label() + ' · ' + (' / '.join(thrown) or '无投掷物')

    def stop_game(self, reason='已退出战斗 · 已保留出战配装'):
        super().stop_game(reason)

    def settle(self):
        host = self.host
        if (host and host.completed_at and not host.settled and self.player and self.player.proc is not None
                and host.player_ready and len(host.rounds) == 5):
            host.settled = True
            self.notice = self.score = host.result
            self.last_match = dict(rounds=list(host.rounds), info=self.notice)

    def action(self, key, action):
        if self.player and self.player.proc is not None:
            return super().action(key, action)
        if action in armory_lab.ACTIONS or action == 'history':
            super().action(0, 'warehouse')
            self.notice = '全部装备已开放，无需水晶或抽奖'
            return
        if action == 'mode14' or action.startswith('map') and action != 'map31':
            super().action(0, 'channel')
            self.notice = '本地 AI 专场仅开放普通变异战 · 死亡沙漠'
            return
        if action == 'start':
            return
        if self.section == 'create' and action == 'create':
            # Stage the original room. Only the player's next click starts the server.
            host = self.host
            self.host = None
            try:
                super().action(0, action)
            finally:
                self.host = host
            self.room.starter = host.start
            self.verify()
            return
        if self.section == 'room' and action in ('playUnity', 'openRoom'):
            self.verify()
        if self.section != 'warehouse':
            return super().action(key, action)

        choice = self.choices.get(action)
        if action == 'searchGear':
            require(self.notify is not None, '搜索窗口不可用')
            updated = self.notify('EDIT', snapshot(self))
            setup(self, updated)
            require(snapshot(self) == updated, '新背包没有正确写入')
            self.page, self.filter = 0, 1
            self.notice = '配装已更新 · 背包 %d' % (self.v['selectedBag'] + 1)
        elif choice and choice['kind'] == 1:
            row = self.save.t['shop_weapon'][choice['itemId']]
            fields = snapshot(self).split(',')
            index = 3 + WIDTH * int(fields[0]) + column_of(row)
            code = row['codeName'].lower()
            fields[index] = '-' if fields[index] == code else code
            setup(self, ','.join(fields))
            self.notice = ('已卸下 ' if fields[index] == '-' else '已装备 ') + choice['name']
        else:
            super().action(key, action)
            if not choice and not action.startswith('bag'):
                return
        if self.notify:
            self.notify('SAVE', snapshot(self))

    def verify(self):
        state = snapshot(self).split(',')
        selected, human, mutant = map(int, state[:3])
        expected = state[3 + WIDTH * selected:3 + WIDTH * (selected + 1)]
        if expected[2] == '-':
            expected[2] = 'dagger'
        verify_room(self, (selected, human, mutant, expected))


def prepare(lab, expected):
    lab.action(0, 'channel')
    lab.action(0, 'mode6')
    lab.action(0, 'create')
    verify_room(lab, expected)
    return lab.room


def verify_room(lab, expected):
    selected, human, mutant, weapons = expected
    require(lab.scene == 31 and lab.mode == 6, '请确认死亡沙漠房间组件')
    room = lab.room
    require(room and len(room.bots) == 15 and room.current['limitNumber'] == 16,
            '房间人数校验失败')
    inv = room.inventory()
    require((inv.selected, inv.human, inv.mutant) == (selected, human, mutant) and
            inv.bio_items == set(arsenal.PROPS), '房间未收到正确的角色和道具')
    check_export(room, weapons)


def check_export(room, weapons):
    slots = room.export(room.current)
    packed = packed_bag(weapons)
    require(slots == (packed if packed[3] != '-' else packed[:3]),
            '出战武器位置校验失败')
    lines = room.loadout.read_text('ascii').splitlines()
    require([s for s in lines if s and not s.startswith('#')] == slots, '房间记录与出战装备不符')


def audit(lab, room):
    # Test real Inventory.equip / Room.export for every item in a disposable profile.
    table = lab.save.t
    with inventory.transaction(lab.save.path) as db:
        inv = inventory.Inventory(db, table)
        ids = {r['code_name']: sid for sid, r in inv.items.items() if r['item_type'] == 1}
    # Synthetic metadata verifies three-way layout without adding smoke to the 2016 catalog.
    require([column_of(dict(type=4, subType=t)) for t in (7, 9, 8)] == [3, 4, 5], '投掷物分类异常')
    full = ['ar15', 'usp45', 'dagger', 'grenade', 'flashgrenade', 'test_smoke']
    require(packed_bag(full) == full, '三类投掷位互相覆盖')
    counts = [0] * WIDTH
    for code, sid in ids.items():
        column = column_of(table['by_code'][code])
        if column >= 3:
            fields = snapshot(lab).split(',')
            fields[3 + int(fields[0]) * WIDTH + column] = code
            setup(lab, ','.join(fields))
        else:
            with inventory.transaction(lab.save.path, True) as db:
                inv = inventory.Inventory(db, table)
                inv.equip(db, inv.selected, sid)
        inv = room.inventory()
        actual = unpack_bag(inv, table['by_code'], inv.selected)
        require(actual[column] == code, '错误的武器位置 ' + code)
        if actual[2] == '-':
            actual[2] = 'dagger'
        check_export(room, actual)
        counts[column] += 1
    require(counts == [146, 39, 40, 19, 1, 0], '武器类别数量错误')
    for op, key, ids in [('equip', 'human', range(1, 21)), ('equip_mutant', 'mutant', range(2001, 2006))]:
        for tid in ids:
            lab.v = lab.save.view(op, tid, 0, lab.v['rev'])
            require(getattr(room.inventory(), key) == tid, '角色切换失败')
    for bag in range(6):
        lab.v = lab.save.view('select_bag', bag, 0, lab.v['rev'])
        require(room.inventory().selected == bag, '背包切换失败')
    print('245 weapons / 146 primary / 39 secondary / 40 melee / 19 grenades / 1 flash / 0 smoke / 25 roles / 8 items / 6 bags OK')


def exercise(lab, data):
    """Drive the original lobby callbacks without opening AIR, Unity or a server."""
    require(snapshot(lab) == data, '配装初值不匹配')
    page = lab.respond(0, 'warehouse')
    require(page['section'] == 'warehouse' and not page['pools'] and
            any(r.get('action') == 'searchGear' for r in page['rows']), '仓库中缺少搜索按钮')
    before = snapshot(lab)
    lab.respond(42, 'draw1')
    require(snapshot(lab) == before and lab.section == 'warehouse', '不应消耗水晶')
    lab.action(0, 'searchGear')
    require(snapshot(lab) != data, '搜索窗口未返回新配装')


def edge_cases(lab):
    lab.leave()
    empty = ','.join(['5', '20', '2004'] + ['-'] * (WIDTH * BAGS))
    prepare(lab, setup(lab, empty))
    require(snapshot(lab) == empty, '默认匕首不能写回背包')
    lab.leave()
    for bad_bag in (['dagger', '-', '-', '-', '-', '-'],
                    ['-', '-', '-', 'grenade', 'highgrenade_g', '-'],
                    ['-', '-', '-', 'grenade', 'grenade', '-'],
                    ['-', '-', '-', 'flashgrenade', 'flashgrenade', '-'],
                    ['-', '-', '-', '-', 'flashgrenade', 'highgrenade'],
                    ['-', '-', '-', '-', '-', 'smoke']):
        bad = empty.split(',')
        bad[-WIDTH:] = bad_bag
        try:
            setup(lab, ','.join(bad))
        except ValueError:
            require(snapshot(lab) == empty, '非法位置不应影响原有背包')
        else:
            raise ValueError('错误位置、缺失装备或同类投掷物未被拒绝')
    flash = empty.split(',')
    flash[-2] = 'flashgrenade'
    prepare(lab, setup(lab, ','.join(flash)))
    require(snapshot(lab).split(',') == flash, '只带闪光弹时回读出错')
    lab.leave()
    repeated = ','.join(['0', '2', '2001'] + ['ak47_g', 'deagle', 'laser_sword', 'grenade', 'flashgrenade', '-'] * BAGS)
    # The item sweep may have needed further copies for other bags. Compare
    # actual per-code quantities, including any preexisting copies.
    def quantities():
        return Counter(r['itemId'] for r in lab.v['warehouse'] if r['kind'] == 1)
    expected_counts = quantities()
    for code in ('ak47_g', 'deagle', 'laser_sword', 'grenade', 'flashgrenade'):
        tid = lab.save.t['by_code'][code]['id']
        expected_counts[tid] = max(expected_counts[tid], BAGS)
    for _ in range(2):
        setup(lab, repeated)
        require(snapshot(lab) == repeated, '跨背包使用同种装备失败')
        require(quantities() == expected_counts, '重复装备数量异常')
    lab.respond(0, 'warehouse')
    lab.respond(0, 'bag5')
    require(lab.v['selectedBag'] == 5, '仓库选择第六背包失败')
    item = lab.v['bagView'][5]['cellMaster']['itemId']
    button = next(k for k, row in lab.choices.items() if row['itemId'] == item)
    lab.action(0, button)
    changed = snapshot(lab).split(',')
    require(changed[-WIDTH] == '-' and all(changed[3 + WIDTH*b] == 'ak47_g' for b in range(5)),
            '卸下武器误改其他背包')
    lab.action(0, button)
    require(snapshot(lab) == '5' + repeated[1:], '装回武器失败')
    for key, col in [('cellBoom1', 3), ('cellBoom2', 4)]:
        lab.respond(0, 'bag5')
        view = lab.v['bagView'][5]
        button = next(k for k, row in lab.choices.items() if row['itemId'] == view[key]['itemId'])
        lab.action(0, button)
        expected = ('5' + repeated[1:]).split(',')
        expected[-WIDTH + col] = '-'
        require(snapshot(lab).split(',') == expected, '卸下投掷物影响了其他栏位')
        lab.action(0, button)
        require(snapshot(lab) == '5' + repeated[1:], '重新装备投掷物失败')
    require('手雷' in lab.gear_label() and '闪光弹' in lab.gear_label(), '投掷物摘要不完整')
    page = lab.respond(0, 'map42')
    require(lab.mode == 6 and lab.scene == 31 and page['section'] == 'create' and
            not any(r.get('action') in ('mode14', 'map42') for r in page['rows']), '需要固定房间模式')
    lab.action(0, 'create')
    require(lab.section == 'room' and not lab.host.active, '等候室不应自动开服')
    print('Empty bags, wrong slots, 6 identical loadouts and local warehouse OK')


def play(lab):
    # The existing local program owns the AIR window and event loop. Supply this
    # session's local Lab only in this interpreter, without changing any files.
    factory = armory_lab.Lab
    require(lab.player is not None and lab.host is not None, '需要支持本地人机的房间组件')
    lab.notify = exchange
    try:
        armory_lab.Lab = lambda display, root: lab
        armory_lab.play(BASE / 'display', lab.save.root)
    finally:
        armory_lab.Lab = factory
    print(lab.score or '本地大厅已关闭。')


def select_host(lab):
    # One isolated interpreter per local session. The launcher holds the
    # verified executable and its settings open throughout this session.
    import local_room
    path = Path(os.environ['D31_LOCAL_HOST'])
    require(path.is_absolute() and path.name == 'RoomHost.exe' and path.is_file()
            and path.with_name('bio.ini').is_file(), '缺少配套的修订房间')
    require(Path(os.environ['D31_COMPONENT_ROOT']).samefile(BASE)
            and isinstance(lab.host, local_room.LocalRoom), '未识别配套的本地组件')
    # Persist only in this short-lived interpreter. No component file is changed.
    local_room.SERVER = path
    return path


def check_host(lab, path):
    # Exercise the normal Create -> Open path without starting either UI or a client.
    observed = set()
    progress = lab.host._progress
    def read_line(line):
        if line.strip() == b'LOCAL_AI_OK ' + os.environ['D31_LOCAL_MODEL'].encode('ascii'):
            observed.add('policy')
        if b'local settings human=100 infected=9000 serumBlocks=1 mother=40000 hero=12000 growth=400 tracers=0 impact=1' in line:
            observed.add('rules')
        progress(line)
    lab.host._progress = read_line
    try:
        lab.action(0, 'openRoom')
        require(lab.host.active and lab.player.proc is None and
                Path(lab.host.proc.args[0]).samefile(path), '未启动修订后的房间')
        require(observed == {'rules', 'policy'}, '推理或规则回读不一致')
        print('HOST_OK', lab.host.inventory, 'rules=ok ai=ok player=off')
    finally:
        lab.host.close()
        lab.host._progress = progress


def main(op, data):
    require(op in ('check', 'audit', 'bridge', 'play', 'hostCheck'), '无效的本地大厅操作')
    with tempfile.TemporaryDirectory(prefix='Desert31-local-') as tmp:
        lab = LocalHall(BASE / 'display', Path(tmp))
        try:
            host_path = select_host(lab)
            selected = setup(lab, data)
            if op == 'play':
                play(lab)
                return
            if op == 'bridge':
                lab.notify = exchange
                exercise(lab, data)
                lab.notify = None
                selected = setup(lab, snapshot(lab))
            room = prepare(lab, selected)
            if op == 'hostCheck':
                check_host(lab, host_path)
            if op == 'audit':
                audit(lab, room)
                edge_cases(lab)
            require(not lab.host.active and lab.player.proc is None, '诊断结束时仍存在对局进程')
            print('ROOM_OK')
        finally:
            lab.leave()


if __name__ == '__main__':
    main(*sys.argv[1:])
