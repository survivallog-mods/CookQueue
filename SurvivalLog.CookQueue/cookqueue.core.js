(function () {
    'use strict';
    if (window.__CK__) return;

    var WIDEN = '.cooking-system:not(.hotpot-view) .right-panel{width:390px}';
    var doneOf = {};

    var CK = {
        parts: [], data: null, allow: {}, cmds: [], doc: null, win: null, obs: null,
        on: false, broken: null, stove: 0, done: -1, doneAt: 0, cooking: false, firstSnapshot: false, lastDoc: null,
        pend: {}, undrained: false, pendAt: 0, hookedDoc: null, drawHook: null, modalHook: null,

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
            try {
                data = JSON.parse(jsonStr);
            } catch (e) {
                return;
            }
            safe(apply)(data);
        },
        send: send,
        release: release,
        lock: lock,
        safe: safe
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

    function ensure(fresh) {
        var p = page();
        if (!p) {
            if (CK.doc) unbind();
            return false;
        }
        if (p.doc !== CK.doc) bind(p, fresh);
        return true;
    }

    function bind(p, fresh) {
        if (CK.doc) unbind();
        CK.doc = p.doc;
        CK.win = p.win;
        CK.done = -1;
        CK.doneAt = 0;
        CK.cooking = false;
        CK.firstSnapshot = true;
        CK.obs = new p.win.MutationObserver(safe(refreshRows));
        CK.obs.observe(p.doc.getElementById('recipeList'), { childList: true });
        if (!fresh) CK.cmds.push({ op: 'refresh' });
    }

    function unbind() {
        withdraw();
        if (CK.obs) CK.obs.disconnect();
        CK.obs = null;
        CK.lastDoc = CK.doc;
        CK.doc = CK.win = null;
    }

    function apply(d) {
        if (!ensure(true) || CK.broken === CK.doc) return;
        if (!CK.undrained) release();
        var stove = stoveOf();
        var cooking = (d.stove && d.stove.phase === 'done') || isCooking(d.tasks);
        if (stove !== CK.stove) CK.done = -1;
        var queueResult = CK.done >= 0 && d.done > CK.done;
        if (CK.firstSnapshot) {
            CK.firstSnapshot = false;
            if (stove !== CK.stove && CK.doc === CK.lastDoc) queueResult = false;
            else if (stove !== 0 && doneOf[stove] !== undefined && d.done > doneOf[stove]) queueResult = true;
            else if (cooking) queueResult = true;
        }
        if (queueResult) CK.doneAt = Date.now();
        if (stove !== 0) doneOf[stove] = d.done || 0;
        CK.stove = stove;
        CK.done = d.done || 0;
        CK.cooking = cooking;
        CK.data = d;
        CK.allow = {};
        var ids = d.allowed || [];
        for (var i = 0; i < ids.length; i++) CK.allow[ids[i]] = 1;
        show();
    }

    function isCooking(tasks) {
        return (tasks || []).some(function (t) { return t.status === 'cooking'; });
    }

    function stoveOf() {
        try {
            return CK.win.pot.getOwnerId() || 0;
        } catch (e) {
            return 0;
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
    }

    function inject() {
        var doc = CK.doc, styled = !!doc.getElementById('cq-style');
        CK.on = true;
        hook();
        if (!styled) {
            var css = WIDEN;
            each(CK.parts, function (part) { css += part.css; });
            var style = doc.createElement('style');
            style.id = 'cq-style';
            style.textContent = css;
            doc.head.appendChild(style);
        }
        each(CK.parts, function (part) { part.mount(doc); });
        if (!styled) CK.win.dispatchEvent(new CK.win.Event('resize'));
    }

    function withdraw() {
        var doc = CK.doc;
        if (!doc) return;
        var styled = !!doc.getElementById('cq-style');
        unhook();
        each(CK.parts, function (part) { part.clean(doc); });
        var style = doc.getElementById('cq-style');
        if (style) style.remove();
        CK.on = false;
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
                    if (CK.mark) CK.mark(recipes);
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

    function refreshRows() {
        each(CK.parts, function (part) {
            if (part.refresh) part.refresh();
        });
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
        each(CK.parts, function (part) {
            if (part.sync) part.sync();
        });
    }

    function fail(e) {
        try {
            withdraw();
        } catch (x) {
            CK.on = false;
        }
        CK.broken = CK.doc;
        console.error('[CookQueue.Ui] 页面结构和预期不符，已撤掉注入: ' + (e && e.message));
    }

    function safe(fn) {
        return function () {
            try {
                return fn.apply(this, arguments);
            } catch (e) {
                fail(e);
            }
        };
    }

    function tick() {
        if (!ensure()) return;
        var now = Date.now();
        each(CK.parts, function (part) {
            if (part.tick) part.tick(now);
        });
    }

    function each(list, fn) {
        Array.prototype.forEach.call(list, fn);
    }

    setInterval(safe(tick), 250);
})();
