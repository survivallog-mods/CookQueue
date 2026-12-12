(function () {
    'use strict';
    var CK = window.__CK__;

    var CSS = [
        '.cq-enq{flex-shrink:0;box-sizing:border-box;min-height:26px;padding:0 9px;border-radius:4px;font-family:inherit;font-size:12px;font-weight:bold;color:#fcfcfc;background:rgba(255,255,255,.07);border:1px solid rgba(255,255,255,.38);cursor:pointer}',
        '.cq-enq:hover:not(:disabled):not(.cq-lack){color:#fbb034;background:rgba(251,176,52,.14);border-color:#fbb034}',
        '.cq-enq:disabled,.cq-enq.cq-lack{opacity:.45;cursor:not-allowed}'
    ].join('');

    var byId = {}, redrawn = null;

    function mark(recipes) {
        if (!CK.on) return;
        recipes = recipes || [];
        var nodes = CK.doc.getElementById('recipeList').children, map = {}, owner = 0, index = 0, i, node, r;
        for (i = 0; i < recipes.length; i++) map[recipes[i].recipeId] = recipes[i];
        for (i = 0; i < nodes.length; i++) {
            node = nodes[i];
            if (node.classList.contains('book-item')) {
                r = recipes[index++];
                owner = r ? r.recipeId : 0;
                node.__cqId = owner;
            } else if (node.classList.contains('recipe-variants')) {
                node.__cqId = owner;
            }
        }
        byId = map;
    }

    function syncButtons() {
        if (!CK.on) return;
        var nodes = CK.doc.getElementById('recipeList').children, recipes = CK.win.State.lastRecipes || [];
        var owner = null, index = 0, i, node, r;
        for (i = 0; i < nodes.length; i++) {
            node = nodes[i];
            if (node.classList.contains('book-item')) {
                r = resolve(recipes, node, index++);
                owner = r && r.variantCount > 1 ? r : null;
                put(node, r && !r.craftLocked && !owner ? r.recipeId : 0);
            } else if (node.classList.contains('recipe-variants')) {
                syncVariants(node, owner);
                owner = null;
            }
        }
    }

    function syncVariants(box, owner) {
        var stamped = byId[box.__cqId];
        var list = stamped || owner ? variants(stamped || owner) : [];
        for (var k = 0; k < box.children.length; k++) {
            put(box.children[k], variantId(box.children[k], list[k], !!stamped));
        }
    }

    function variantId(row, v, stamped) {
        if (!v || v.LockText) return 0;
        if (!stamped && text(row, '.variant-cost') !== costText(v)) return 0;
        return v.RecipeId;
    }

    function put(row, id) {
        var btn = row.querySelector('.cq-enq');
        if (!id || !CK.allow[id] || lacking(id) && row.classList.contains('insuff')) {
            if (btn) btn.remove();
            return;
        }
        if (!btn) {
            btn = CK.doc.createElement('button');
            btn.type = 'button';
            btn.className = 'cq-enq';
            btn.textContent = '排队';
            btn.addEventListener('click', CK.safe(onClick));
            row.appendChild(btn);
        }
        btn.setAttribute('data-key', 'r' + id);
        lock(btn);
    }

    function lacking(id) {
        return !!CK.ok && !CK.ok[id];
    }

    function lock(btn) {
        var key = btn.getAttribute('data-key'), lack = lacking(key.slice(1));
        btn.disabled = !!CK.pend[key];
        btn.classList.toggle('cq-lack', lack);
        btn.title = lack ? '食材不够，或已被队列里排在前面的任务占用' : '';
    }

    function onClick(e) {
        e.stopPropagation();
        var btn = e.currentTarget, id = +btn.getAttribute('data-key').slice(1);
        CK.send(btn.classList.contains('cq-lack') ? { op: 'why', recipeId: id } : { op: 'enqueue', recipeId: id }, btn.getAttribute('data-key'));
    }

    function resolve(recipes, row, index) {
        if (byId[row.__cqId]) return byId[row.__cqId];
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

    function costText(v) {
        return String(v.CostText || '').replace(/\|/g, ' · ');
    }

    function text(row, selector) {
        var node = row.querySelector(selector);
        if (!node) return '';
        return node.firstChild && node.firstChild.nodeType === 3 ? node.firstChild.data : node.textContent;
    }

    function mount(doc) {
        if (redrawn !== doc) {
            redrawn = doc;
            var first = doc.querySelector('#recipeList .book-item');
            if (CK.win.State.lastRecipes.length && !(first && first.__cqId)) CK.win.renderRecipeListFromData(CK.win.State.lastRecipes);
        }
        syncButtons();
    }

    function clean(doc) {
        each(doc.querySelectorAll('.cq-enq'), function (btn) {
            btn.remove();
        });
        each(doc.querySelectorAll('#recipeList .book-item, #recipeList .recipe-variants'), function (el) {
            delete el.__cqId;
        });
        byId = {};
        redrawn = null;
    }

    function sync() {
        each(CK.doc.querySelectorAll('.cq-enq'), lock);
    }

    function each(list, fn) {
        Array.prototype.forEach.call(list, fn);
    }

    CK.mark = mark;
    CK.parts.push({ css: CSS, mount: mount, clean: clean, refresh: syncButtons, sync: sync });
})();
