(function () {
    'use strict';
    var CK = window.__CK__;

    var CSS = [
        '.cq-capsule{margin-left:auto;box-sizing:border-box;display:inline-flex;align-items:center;gap:6px;height:26px;padding:0 11px;border-radius:13px;font-family:inherit;font-size:12px;font-weight:bold;letter-spacing:0;text-shadow:none;text-transform:none;color:#fbb034;background:rgba(20,15,12,.8);border:1px solid rgba(251,176,52,.5);cursor:pointer}',
        '.cq-capsule:hover{background:rgba(251,176,52,.14);border-color:#fbb034}',
        '.cq-badge{box-sizing:border-box;min-width:18px;height:18px;padding:0 5px;border-radius:9px;display:inline-flex;align-items:center;justify-content:center;font-size:11px;font-weight:bold;color:#231a05;background:#fbb034}',
        '.cq-badge.zero{color:#fbb034;background:rgba(251,176,52,.18)}',
        '#cq-panel{position:absolute;left:12px;top:50%;transform:translateY(-50%);z-index:160;display:none;box-sizing:border-box;width:274px;max-height:92%;flex-direction:column;overflow:hidden;border-radius:12px;background:linear-gradient(168deg,rgba(42,32,27,.97),rgba(22,16,14,.98));border:1px solid rgba(251,176,52,.4);box-shadow:0 16px 50px rgba(0,0,0,.65)}',
        '#cq-panel.open{display:flex}',
        '#cq-panel button{box-sizing:border-box;font-family:inherit;cursor:pointer}',
        '#cq-panel button:disabled{opacity:.45;cursor:not-allowed}',
        '#cq-panel .cq-head{display:flex;align-items:center;gap:8px;padding:11px 12px 9px;border-bottom:1px solid rgba(255,255,255,.1);font-size:15px;font-weight:bold;letter-spacing:1px}',
        '#cq-panel .cq-x{margin-left:auto;padding:0 6px;border:none;border-radius:5px;background:none;color:#a09a95;font-size:18px;line-height:1}',
        '#cq-panel .cq-x:hover{color:#fff;background:rgba(255,255,255,.08)}',
        '#cq-panel .cq-st{padding:8px 12px 10px;border-bottom:1px solid rgba(255,255,255,.08);font-size:12px;color:#c0c0c0}',
        '#cq-panel .cq-r{display:flex;justify-content:space-between;gap:8px;margin-bottom:4px}',
        '#cq-panel .cq-v{color:#fcfcfc}',
        '#cq-panel .cq-bar{height:5px;border-radius:3px;background:rgba(0,0,0,.5);overflow:hidden;margin-bottom:10px}',
        '#cq-panel .cq-bar i{display:block;height:100%;background:linear-gradient(90deg,#e67e22,#fbb034)}',
        '#cq-panel .cq-pause{display:none;margin:8px 12px 0;padding:7px 10px;border-radius:8px;font-size:12px;color:#f0a0a0;border:1px solid rgba(224,85,85,.5);background:rgba(224,85,85,.1)}',
        '#cq-panel .cq-pause.show{display:block}',
        '#cq-panel .cq-resume{margin-left:8px;padding:1px 10px;border-radius:10px;font-size:12px;font-weight:bold;color:#fbb034;border:1px solid #fbb034;background:rgba(251,176,52,.16)}',
        '#cq-panel .cq-resume:hover:not(:disabled){background:rgba(251,176,52,.3)}',
        '#cq-panel .cq-list{flex:1;overflow-y:auto;padding:8px 10px;display:flex;flex-direction:column;gap:7px}',
        '#cq-panel .cq-list::-webkit-scrollbar{width:4px}',
        '#cq-panel .cq-list::-webkit-scrollbar-thumb{background:rgba(255,255,255,0.2);border-radius:2px}',
        '#cq-panel .cq-empty{padding:24px 0;text-align:center;font-size:12px;line-height:1.8;color:#a09a95}',
        '#cq-panel .cq-tk{padding:7px 9px 8px 11px;border-radius:9px;background:#1b1512;border:1px solid rgba(255,255,255,.13)}',
        '#cq-panel .cq-tk.making{border-color:rgba(251,176,52,.55)}',
        '#cq-panel .cq-tk.blocked{border-color:rgba(224,85,85,.6);background:rgba(224,85,85,.07)}',
        '#cq-panel .cq-top{display:flex;align-items:center;gap:8px}',
        '#cq-panel .cq-ico{flex-shrink:0;width:24px;height:24px;display:flex;align-items:center;justify-content:center;border-radius:4px;font-size:12px;font-weight:bold;color:#fbb034;background:rgba(0,0,0,.45)}',
        '#cq-panel .cq-name{min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-size:13px;font-weight:bold}',
        '#cq-panel .cq-cnt{font-size:11px;color:#a09a95}',
        '#cq-panel .cq-del{margin-left:auto;padding:0 5px;border:none;border-radius:4px;background:none;color:#a09a95;font-size:16px;line-height:1}',
        '#cq-panel .cq-del:hover:not(:disabled){color:#ff8f8f;background:rgba(224,85,85,.12)}',
        '#cq-panel .cq-stt{margin-top:3px;font-size:11px;color:#a09a95}',
        '#cq-panel .cq-tk.making .cq-stt{color:#fbb034}',
        '#cq-panel .cq-tk.blocked .cq-stt{color:#f0a0a0}',
        '#cq-panel .cq-prog{display:none;height:4px;margin-top:6px;border-radius:2px;overflow:hidden;background:rgba(0,0,0,.5)}',
        '#cq-panel .cq-tk.making .cq-prog{display:block}',
        '#cq-panel .cq-prog i{display:block;height:100%;background:#fbb034;transition:width .4s}',
        '#cq-panel .cq-cfm{display:none;margin-top:6px;padding:5px 8px;border-radius:6px;font-size:12px;color:#fff;background:rgba(224,85,85,.3);border:1px solid rgba(224,85,85,.7)}',
        '#cq-panel .cq-tk.confirm .cq-cfm{display:block}',
        '#cq-panel .cq-foot{padding:8px 12px 10px;border-top:1px solid rgba(255,255,255,.08);font-size:11px;color:#a09a95}'
    ].join('');

    var SHELL =
        '<div class="cq-head">烹饪队列 <span class="cq-badge zero" id="cq-nbadge">0</span>' +
        '<button type="button" class="cq-x" id="cq-close" title="收起（队列继续后台执行）" aria-label="收起队列面板">×</button></div>' +
        '<div class="cq-st"><div class="cq-r"><span id="cq-stove"></span><span class="cq-v" id="cq-fuel"></span></div>' +
        '<div class="cq-bar" id="cq-fuelbar"><i></i></div><div class="cq-r"><span id="cq-cook"></span></div></div>' +
        '<div class="cq-pause" id="cq-pause"><span id="cq-pause-txt"></span>' +
        '<button type="button" class="cq-resume" id="cq-resume" data-key="resume">继续</button></div>' +
        '<div class="cq-list" id="cq-list"></div><div class="cq-foot" id="cq-foot"></div>';

    var open = false, sig = '', confirm = 0, confirmAt = 0, stoveName = null;

    function mount(doc) {
        if (!doc.getElementById('cq-capsule')) {
            var capsule = doc.createElement('button');
            capsule.type = 'button';
            capsule.id = 'cq-capsule';
            capsule.className = 'cq-capsule';
            capsule.innerHTML = '队列 <span class="cq-badge zero" id="cq-badge">0</span>';
            capsule.addEventListener('click', CK.safe(toggle));
            doc.getElementById('recipePanelTitle').appendChild(capsule);
        }
        if (!doc.getElementById('cq-panel')) {
            var panel = doc.createElement('div');
            panel.id = 'cq-panel';
            panel.innerHTML = SHELL;
            panel.addEventListener('click', CK.safe(onPanel));
            panel.classList.toggle('open', open);
            doc.getElementById('cookingSystem').appendChild(panel);
        }
        render();
    }

    function clean(doc) {
        each(doc.querySelectorAll('#cq-capsule, #cq-panel'), function (el) { el.remove(); });
        sig = '';
        confirm = 0;
        stoveName = null;
    }

    function tick(now) {
        syncStoveName();
        if (CK.pendAt && now - CK.pendAt > 3000) CK.release();
        if (confirm && now - confirmAt > 3000) armConfirm(0);
        if (CK.on && now - CK.doneAt < 2000) checkModal();
    }

    function syncStoveName() {
        var name = CK.win.State.workbenchName;
        if (name === stoveName) return;
        stoveName = name;
        sig = '';
        render();
    }

    function render() {
        var d = CK.data, doc = CK.doc, panel = doc.getElementById('cq-panel');
        if (!d || !panel) return;
        var tasks = d.tasks || [], sv = d.stove || {};
        var next = JSON.stringify([tasks, sv.heat, sv.heatPct, sv.phase, sv.cooking, d.pause, d.resume, d.reserved, confirm]);
        if (next !== sig) {
            sig = next;
            draw(doc, d, tasks, sv);
        }
        progress(panel, sv);
        if (Date.now() - CK.doneAt < 2000) checkModal();
    }

    function draw(doc, d, tasks, sv) {
        var fuel = sv.heat === 'fuel';
        setBadge(doc.getElementById('cq-badge'), tasks.length);
        setBadge(doc.getElementById('cq-nbadge'), tasks.length);
        doc.getElementById('cq-stove').textContent = stoveLabel(sv);
        doc.getElementById('cq-fuel').textContent = fuelLabel(sv);
        var bar = doc.getElementById('cq-fuelbar');
        bar.style.display = fuel && sv.phase ? '' : 'none';
        bar.firstElementChild.style.width = (fuel ? sv.heatPct : 0) + '%';
        doc.getElementById('cq-pause').classList.toggle('show', !!d.pause);
        doc.getElementById('cq-pause-txt').textContent = d.resume ? '你手动停止了这一锅' : '队列已暂停：' + d.pause + '——解除后自动继续';
        doc.getElementById('cq-resume').style.display = d.resume ? '' : 'none';
        doc.getElementById('cq-foot').textContent = d.reserved
            ? '记账食材 ' + d.reserved + ' 件，都还在原处，轮到才搬上灶台' : '没有在原处等着的记账食材';
        doc.getElementById('cq-list').innerHTML = tasks.length
            ? rows(tasks) : '<div class="cq-empty">队列为空<br>在菜谱书点「排队」，关掉界面也会继续做</div>';
        CK.lock();
    }

    function stoveLabel(sv) {
        if (!sv.phase) return '灶台不可用';
        return (CK.win.State.workbenchName || '灶台') + ' · ' + (sv.heat === 'fuel' ? '燃料' : '电力');
    }

    function fuelLabel(sv) {
        if (!sv.phase) return '';
        if (sv.heat !== 'fuel') return '电力驱动';
        return sv.heatPct ? '剩余 ' + sv.heatPct + '%' : '已烧完';
    }

    function cookLabel(sv) {
        if (sv.phase === 'idle') return '灶台空闲';
        if (sv.phase === 'done') return '成品待领取：' + sv.cooking;
        if (sv.phase === 'cooking') return '正在做：' + sv.cooking + ' ' + sv.progress + '%';
        return '';
    }

    function progress(panel, sv) {
        panel.querySelector('#cq-cook').textContent = cookLabel(sv);
        var task = panel.querySelector('.cq-tk.making');
        if (!task) return;
        task.querySelector('.cq-stt').textContent = '烹饪中 ' + sv.progress + '%';
        task.querySelector('.cq-prog i').style.width = sv.progress + '%';
    }

    function setBadge(el, n) {
        el.textContent = n;
        el.className = 'cq-badge' + (n ? '' : ' zero');
    }

    function rows(tasks) {
        return tasks.slice().sort(byStatus).map(taskHtml).join('');
    }

    function byStatus(a, b) {
        return rank(a) - rank(b);
    }

    function rank(t) {
        return t.status === 'cooking' ? 0 : t.status === 'blocked' ? 1 : 2;
    }

    function taskHtml(t) {
        var making = t.status === 'cooking';
        var cls = making ? ' making' : t.status === 'blocked' ? ' blocked' : '';
        var armed = making && confirm === t.id;
        return '<div class="cq-tk' + cls + (armed ? ' confirm' : '') + '">' +
            '<div class="cq-top">' +
            '<span class="cq-ico">' + esc(t.name.charAt(0)) + '</span>' +
            '<span class="cq-name">' + esc(t.name) + '</span>' +
            '<span class="cq-cnt">第 ' + (t.total - t.left + 1) + ' / ' + t.total + ' 份</span>' +
            '<button type="button" class="cq-del" data-key="t' + t.id + '" data-id="' + t.id + '" title="取消" aria-label="取消' + esc(t.name) + '">×</button>' +
            '</div>' +
            '<div class="cq-stt">' + esc(statusText(t)) + '</div>' +
            '<div class="cq-prog"><i></i></div>' +
            (armed ? '<div class="cq-cfm">再点一次确认停火（已烧的燃料不退）</div>' : '') +
            '</div>';
    }

    function statusText(t) {
        if (t.status === 'cooking') return '烹饪中';
        if (t.status === 'blocked') return '已挂起 · ' + (t.reason || '');
        var names = (t.inged || []).filter(Boolean);
        return names.length ? '排队中 · 记账 ' + names.join('、') : '排队中';
    }

    function onPanel(e) {
        var btn = e.target.closest('button');
        if (!btn) return;
        if (btn.id === 'cq-close') toggle();
        else if (btn.classList.contains('cq-del')) cancel(btn);
        else if (btn.id === 'cq-resume') CK.send({ op: 'resume' }, 'resume');
    }

    function cancel(btn) {
        var id = +btn.getAttribute('data-id');
        var task = (CK.data.tasks || []).filter(function (t) { return t.id === id; })[0];
        if (task && task.status === 'cooking' && confirm !== id) {
            armConfirm(id);
            return;
        }
        armConfirm(0);
        CK.send({ op: 'cancel', id: id }, btn.getAttribute('data-key'));
    }

    function armConfirm(id) {
        confirm = id;
        confirmAt = Date.now();
        sig = '';
        render();
    }

    function toggle() {
        open = !open;
        CK.doc.getElementById('cq-panel').classList.toggle('open', open);
    }

    function checkModal() {
        var overlay = CK.doc.getElementById('modalOverlay');
        if (overlay && overlay.style.display === 'flex') CK.win.closeModal();
    }

    function sync() {
        each(CK.doc.querySelectorAll('#cq-panel [data-key]'), function (btn) {
            btn.disabled = !!CK.pend[btn.getAttribute('data-key')];
        });
    }

    function esc(s) {
        return String(s == null ? '' : s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }

    function each(list, fn) {
        Array.prototype.forEach.call(list, fn);
    }

    CK.parts.push({ css: CSS, mount: mount, clean: clean, tick: tick, sync: sync });
})();
