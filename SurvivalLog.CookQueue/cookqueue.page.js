(function () {
    'use strict';
    if (window.__CK__) return;

    var CSS = [
        '.cooking-system:not(.hotpot-view) .right-panel{width:390px}',
        '.cq-enq{flex-shrink:0;box-sizing:border-box;min-height:26px;padding:0 9px;border-radius:4px;font-family:inherit;font-size:12px;font-weight:bold;color:#fcfcfc;background:rgba(255,255,255,.07);border:1px solid rgba(255,255,255,.38);cursor:pointer}',
        '.cq-enq:hover:not(:disabled){color:#fbb034;background:rgba(251,176,52,.14);border-color:#fbb034}',
        '.cq-enq:disabled{opacity:.45;cursor:not-allowed}',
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

    var CK = {
        data: null, allow: {}, byId: {}, doc: null, win: null, obs: null, on: false, name: '', sig: '', cmds: [],
        open: false, pend: {}, undrained: false, pendAt: 0, confirm: 0, confirmAt: 0,
        done: 0, doneAt: 0, cooking: false, hookedDoc: null, redrawn: null, drawHook: null, modalHook: null,

        ui: function () { return page() ? 2 : 1; },
        drain: function () {
            if (!CK.cmds.length) return '';
            CK.undrained = false;
            var out = JSON.stringify(CK.cmds);
            CK.cmds.length = 0;
            return out;
        },
        setData: function (jsonStr) {
            var data;
            try { data = JSON.parse(jsonStr); } catch (e) { return; }
            apply(data);
        }
    };
    window.__CK__ = CK;

    function page() {
        var frame = document.getElementById('Cooking');
        if (!frame || frame.style.display === 'none') return null;
        try {
            var doc = frame.contentDocument, win = frame.contentWindow;
            if (doc && doc.getElementById('recipeList') && win.State) return { doc: doc, win: win };
        } catch (e) { }
        return null;
    }

    function ensure() {
        var p = page();
        if (!p) {
            if (CK.doc) unbind();
            return false;
        }
        if (p.doc !== CK.doc) bind(p);
        return true;
    }

    function bind(p) {
        if (CK.doc) unbind();
        CK.doc = p.doc;
        CK.win = p.win;
        CK.obs = new p.win.MutationObserver(syncButtons);
        CK.obs.observe(p.doc.getElementById('recipeList'), { childList: true });
        show();
    }

    function unbind() {
        if (CK.obs) CK.obs.disconnect();
        CK.obs = null;
        CK.name = null;
        CK.on = false;
        CK.byId = {};
        CK.doc = CK.win = null;
        CK.sig = '';
        CK.confirm = 0;
    }

    function apply(d) {
        if (!CK.undrained) release();
        if (d.done > CK.done) CK.doneAt = Date.now();
        CK.done = d.done || 0;
        CK.cooking = (d.stove && d.stove.phase === 'done') || (d.tasks || []).some(function (t) { return t.status === 'cooking'; });
        CK.data = d;
        CK.allow = {};
        var ids = d.allowed || [];
        for (var i = 0; i < ids.length; i++) CK.allow[ids[i]] = 1;
        if (ensure()) {
            show();
            if (Date.now() - CK.doneAt < 2000) checkModal();
        }
    }

    function show() {
        var d = CK.data;
        if (!d || !CK.doc) return;
        if (!d.supported) {
            withdraw();
            return;
        }
        inject();
        syncButtons();
        render();
    }

    function inject() {
        var doc = CK.doc;
        CK.on = true;
        hook();
        if (CK.redrawn !== doc) {
            CK.redrawn = doc;
            var first = doc.querySelector('#recipeList .book-item');
            if (CK.win.State.lastRecipes.length && !(first && first.__cqId)) CK.win.renderRecipeListFromData(CK.win.State.lastRecipes);
        }
        if (!doc.getElementById('cq-style')) {
            var style = doc.createElement('style');
            style.id = 'cq-style';
            style.textContent = CSS;
            doc.head.appendChild(style);
            CK.win.dispatchEvent(new CK.win.Event('resize'));
        }
        if (!doc.getElementById('cq-capsule')) {
            var capsule = doc.createElement('button');
            capsule.type = 'button';
            capsule.id = 'cq-capsule';
            capsule.className = 'cq-capsule';
            capsule.innerHTML = '队列 <span class="cq-badge zero" id="cq-badge">0</span>';
            capsule.addEventListener('click', toggle);
            doc.getElementById('recipePanelTitle').appendChild(capsule);
        }
        if (!doc.getElementById('cq-panel')) {
            var panel = doc.createElement('div');
            panel.id = 'cq-panel';
            panel.innerHTML = SHELL;
            panel.addEventListener('click', onPanel);
            panel.classList.toggle('open', CK.open);
            doc.getElementById('cookingSystem').appendChild(panel);
        }
    }

    function withdraw() {
        var doc = CK.doc, styled = !!doc.getElementById('cq-style');
        unhook();
        each(doc.querySelectorAll('#cq-style, #cq-capsule, #cq-panel, .cq-enq'), function (el) { el.remove(); });
        each(doc.querySelectorAll('#recipeList .book-item, #recipeList .recipe-variants'), function (el) { delete el.__cqId; });
        CK.on = false;
        CK.byId = {};
        CK.redrawn = null;
        CK.sig = '';
        CK.confirm = 0;
        if (styled) CK.win.dispatchEvent(new CK.win.Event('resize'));
    }

    function hook() {
        var win = CK.win;
        if (CK.hookedDoc === CK.doc) return;
        CK.hookedDoc = CK.doc;
        CK.drawHook = wrap(win, 'renderRecipeListFromData', function (draw) {
            return function (recipes) {
                var out = draw.apply(this, arguments);
                try {
                    mark(recipes);
                } catch (e) { }
                return out;
            };
        });
        CK.modalHook = wrap(win, 'showCookingModal', function (show) {
            return function () {
                if (CK.on && (CK.cooking || Date.now() - CK.doneAt < 3000)) return;
                return show.apply(this, arguments);
            };
        });
    }

    function unhook() {
        var win = CK.win;
        if (win.renderRecipeListFromData === CK.drawHook) win.renderRecipeListFromData = CK.drawHook.orig;
        if (win.showCookingModal === CK.modalHook) win.showCookingModal = CK.modalHook.orig;
        CK.hookedDoc = null;
    }

    function wrap(win, name, make) {
        var orig = win[name], fn = make(orig);
        fn.orig = orig;
        win[name] = fn;
        return fn;
    }

    function mark(recipes) {
        if (!CK.on) return;
        recipes = recipes || [];
        var nodes = CK.doc.getElementById('recipeList').children, byId = {}, owner = 0, index = 0, i, node, r;
        for (i = 0; i < recipes.length; i++) byId[recipes[i].recipeId] = recipes[i];
        for (i = 0; i < nodes.length; i++) {
            node = nodes[i];
            if (node.classList.contains('book-item')) {
                r = recipes[index++];
                owner = r ? r.recipeId : 0;
                node.__cqId = owner;
            } else if (node.classList.contains('recipe-variants')) node.__cqId = owner;
        }
        CK.byId = byId;
    }

    function syncButtons() {
        var d = CK.data, doc = CK.doc;
        if (!d || !doc || !d.supported) return;
        var nodes = doc.getElementById('recipeList').children, recipes = CK.win.State.lastRecipes || [];
        var vs = [], index = 0, i, k, node, row, own;
        for (i = 0; i < nodes.length; i++) {
            node = nodes[i];
            if (node.classList.contains('book-item')) {
                var r = resolve(recipes, node, index++);
                vs = r && r.variantCount > 1 ? variants(r) : [];
                put(node, r && !r.craftLocked && !vs.length ? r.recipeId : 0);
            } else if (node.classList.contains('recipe-variants')) {
                own = CK.byId[node.__cqId];
                vs = own ? variants(own) : vs;
                for (k = 0; k < node.children.length; k++) {
                    row = node.children[k];
                    put(row, vs[k] && !vs[k].LockText && (own || text(row, '.variant-cost') === String(vs[k].CostText || '').replace(/\|/g, ' · ')) ? vs[k].RecipeId : 0);
                }
                vs = [];
            }
        }
    }

    function put(row, id) {
        var btn = row.querySelector('.cq-enq');
        if (!id || !CK.allow[id]) {
            if (btn) btn.remove();
            return;
        }
        if (!btn) {
            btn = CK.doc.createElement('button');
            btn.type = 'button';
            btn.className = 'cq-enq';
            btn.textContent = '排队';
            btn.addEventListener('click', onEnqueue);
            row.appendChild(btn);
        }
        btn.setAttribute('data-key', 'r' + id);
        btn.disabled = !!CK.pend['r' + id];
    }

    function resolve(recipes, row, index) {
        if (CK.byId[row.__cqId]) return CK.byId[row.__cqId];
        var name = text(row, '.book-nm'), locked = row.classList.contains('craft-locked'), hit = null;
        if (same(recipes[index], name, locked)) return recipes[index];
        for (var i = 0; i < recipes.length; i++) {
            if (!same(recipes[i], name, locked)) continue;
            if (hit) return null;
            hit = recipes[i];
        }
        return hit;
    }

    function same(r, name, locked) {
        return !!r && r.name === name && !!r.craftLocked === locked;
    }

    function variants(r) {
        try {
            r = JSON.parse(r.variantsJson);
            return Array.isArray(r) ? r : [];
        } catch (e) {
            return [];
        }
    }

    function render() {
        var d = CK.data, doc = CK.doc, panel = doc && doc.getElementById('cq-panel');
        if (!d || !panel) return;
        var tasks = d.tasks || [], sv = d.stove || {};
        var sig = JSON.stringify([tasks, sv.heat, sv.heatPct, sv.phase, sv.cooking, d.pause, d.resume, d.reserved, CK.confirm]);
        if (sig === CK.sig) {
            progress(panel, sv);
            return;
        }
        CK.sig = sig;
        var n = tasks.length, fuel = sv.heat === 'fuel';
        setBadge(doc.getElementById('cq-badge'), n);
        setBadge(doc.getElementById('cq-nbadge'), n);
        doc.getElementById('cq-stove').textContent = sv.phase
            ? (CK.win.State.workbenchName || '灶台') + ' · ' + (fuel ? '燃料' : '电力') : '灶台不可用';
        doc.getElementById('cq-fuel').textContent = !sv.phase ? '' : !fuel ? '电力驱动' : sv.heatPct ? '剩余 ' + sv.heatPct + '%' : '已烧完';
        var bar = doc.getElementById('cq-fuelbar');
        bar.style.display = fuel && sv.phase ? '' : 'none';
        bar.firstElementChild.style.width = (fuel ? sv.heatPct : 0) + '%';
        var pause = doc.getElementById('cq-pause');
        pause.classList.toggle('show', !!d.pause);
        doc.getElementById('cq-pause-txt').textContent = d.resume ? '你手动停止了这一锅' : '队列已暂停：' + d.pause + '——解除后自动继续';
        doc.getElementById('cq-resume').style.display = d.resume ? '' : 'none';
        doc.getElementById('cq-foot').textContent = d.reserved
            ? '记账食材 ' + d.reserved + ' 件，都还在原处，轮到才搬上灶台' : '没有在原处等着的记账食材';
        doc.getElementById('cq-list').innerHTML = n ? rows(tasks) : '<div class="cq-empty">队列为空<br>在菜谱书点「排队」，关掉界面也会继续做</div>';
        progress(panel, sv);
        lock();
    }

    function rows(tasks) {
        return tasks.slice().sort(function (a, b) { return rank(a) - rank(b); }).map(function (t) {
            var making = t.status === 'cooking', confirm = making && CK.confirm === t.id;
            return '<div class="cq-tk' + (making ? ' making' : t.status === 'blocked' ? ' blocked' : '') + (confirm ? ' confirm' : '') + '">' +
                '<div class="cq-top"><span class="cq-ico">' + esc(t.name.charAt(0)) + '</span><span class="cq-name">' + esc(t.name) + '</span>' +
                '<span class="cq-cnt">第 ' + (t.total - t.left + 1) + ' / ' + t.total + ' 份</span>' +
                '<button type="button" class="cq-del" data-key="t' + t.id + '" data-id="' + t.id + '" title="取消" aria-label="取消' + esc(t.name) + '">×</button></div>' +
                '<div class="cq-stt">' + esc(statusText(t)) + '</div><div class="cq-prog"><i></i></div>' +
                (confirm ? '<div class="cq-cfm">再点一次确认停火（已烧的燃料不退）</div>' : '') + '</div>';
        }).join('');
    }

    function rank(t) {
        return t.status === 'cooking' ? 0 : t.status === 'blocked' ? 1 : 2;
    }

    function statusText(t) {
        if (t.status === 'cooking') return '烹饪中';
        if (t.status === 'blocked') return '已挂起 · ' + (t.reason || '');
        var names = (t.inged || []).filter(Boolean);
        return names.length ? '排队中 · 记账 ' + names.join('、') : '排队中';
    }

    function progress(panel, sv) {
        panel.querySelector('#cq-cook').textContent = sv.phase === 'idle' ? '灶台空闲'
            : sv.phase === 'done' ? '成品待领取：' + sv.cooking
            : sv.phase === 'cooking' ? '正在做：' + sv.cooking + ' ' + sv.progress + '%' : '';
        var task = panel.querySelector('.cq-tk.making');
        if (!task) return;
        task.querySelector('.cq-stt').textContent = '烹饪中 ' + sv.progress + '%';
        task.querySelector('.cq-prog i').style.width = sv.progress + '%';
    }

    function setBadge(el, n) {
        el.textContent = n;
        el.className = 'cq-badge' + (n ? '' : ' zero');
    }

    function onEnqueue(e) {
        e.stopPropagation();
        var key = e.currentTarget.getAttribute('data-key');
        send({ op: 'enqueue', recipeId: +key.slice(1) }, key);
    }

    function onPanel(e) {
        var btn = e.target.closest('button');
        if (!btn) return;
        if (btn.id === 'cq-close') toggle();
        else if (btn.classList.contains('cq-del')) cancel(btn);
        else if (btn.id === 'cq-resume') send({ op: 'resume' }, 'resume');
    }

    function cancel(btn) {
        var id = +btn.getAttribute('data-id');
        var task = (CK.data.tasks || []).filter(function (t) { return t.id === id; })[0];
        if (task && task.status === 'cooking' && CK.confirm !== id) CK.confirm = id;
        else {
            CK.confirm = 0;
            send({ op: 'cancel', id: id }, btn.getAttribute('data-key'));
        }
        CK.confirmAt = Date.now();
        CK.sig = '';
        render();
    }

    function toggle() {
        CK.open = !CK.open;
        CK.doc.getElementById('cq-panel').classList.toggle('open', CK.open);
    }

    function send(cmd, key) {
        CK.cmds.push(cmd);
        CK.pend[key] = 1;
        CK.undrained = true;
        CK.pendAt = Date.now();
        lock();
    }

    function release() {
        if (!CK.pendAt) return;
        CK.pend = {};
        CK.pendAt = 0;
        lock();
    }

    function lock() {
        var doc = CK.doc;
        if (!doc) return;
        each(doc.querySelectorAll('.cq-enq, #cq-panel [data-key]'), function (el) {
            el.disabled = !!CK.pend[el.getAttribute('data-key')];
        });
    }

    function checkModal() {
        var overlay = CK.doc.getElementById('modalOverlay');
        if (overlay && overlay.style.display === 'flex') CK.win.closeModal();
    }

    function tick() {
        if (!ensure()) return;
        var now = Date.now();
        if (CK.win.State.workbenchName !== CK.name) {
            CK.name = CK.win.State.workbenchName;
            CK.sig = '';
            render();
        }
        if (CK.pendAt && now - CK.pendAt > 3000) release();
        if (CK.confirm && now - CK.confirmAt > 3000) {
            CK.confirm = 0;
            CK.sig = '';
            render();
        }
        if (now - CK.doneAt < 2000) checkModal();
    }

    function text(el, selector) {
        var node = el.querySelector(selector);
        if (!node) return '';
        return node.firstChild && node.firstChild.nodeType === 3 ? node.firstChild.data : node.textContent;
    }

    function esc(s) {
        return String(s == null ? '' : s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }

    function each(list, fn) {
        Array.prototype.forEach.call(list, fn);
    }

    setInterval(function () {
        try {
            tick();
        } catch (e) { }
    }, 250);
})();
