this.a2v10 = this.a2v10 || {};
(function (exports, platform, vue) {
    'use strict';

    // What the shell takes from the platform (a2v10-core.js, loaded before): the registries of app.js and the
    // vocabulary. The std:* modules come untyped, as the Net48 shell took them.
    const app = window.app;
    function require$1(name) {
        return platform.require(name);
    }
    function component(name) {
        return platform.component(name);
    }

    // std:modal (Net48 components/modal.js) and the directives of a dialog's markup: v-drag-window, v-modal-width,
    // v-maximize, v-modal-placement. Unchanged in behaviour; Vue 3's hooks (inserted is mounted, destroyed unmounted).
    // v-modal-placement reached the modal through mw.__vue__ (Vue 2 only); here the modal window carries a setter.
    const modalTemplate = `
<div class="modal-window modal-animation-window" @keydown.tab="tabPress" :class="mwClass" ref=dialog>
	<include v-if="isInclude" class="modal-body" :src="dialog.url" :done="loaded" :inside-dialog="true"></include>
	<div v-else class="modal-body">
		<div class="modal-header" v-drag-window><span v-text="title"></span><button ref='btnclose' class="btnclose" @click.prevent="modalClose(false)">&#x2715;</button></div>
		<div :class="bodyClass">
			<i v-if="hasIcon" :class="iconClass" />
			<div class="modal-body-content">
				<div v-html="messageText()" />
				<ul v-if="hasList" class="modal-error-list">
					<li v-for="(itm, ix) in dialog.list" :key="ix" v-text="itm"/>
				</ul>
			</div>
		</div>
		<div class="modal-footer">
			<button class="btn btn-default" v-for="(btn, index) in buttons"  :key="index" @click.prevent="modalClose(btn.result)" v-text="btn.text"/>
		</div>
	</div>
</div>
`;
    const setWidthComponent = {
        mounted(el, binding) {
            // TODO: width or cssClass???
            const mw = el.closest('.modal-window');
            if (mw) {
                if (binding.value.width)
                    mw.style.width = binding.value.width;
                const cssClass = binding.value.cssClass;
                switch (cssClass) {
                    case 'modal-large':
                        mw.style.width = '800px'; // from less
                        break;
                    case 'modal-small':
                        mw.style.width = '350px'; // from less
                        break;
                }
                if (binding.value.minWidth)
                    mw.style.minWidth = binding.value.minWidth;
            }
        }
    };
    const maximizeComponent = {
        mounted(el, binding) {
            const mw = el.closest('.modal-window');
            if (mw && binding.value)
                mw.setAttribute('maximize', 'true');
        }
    };
    const modalPlacementComponent = {
        mounted(el, binding) {
            if (!binding.value)
                return;
            const mw = el.closest('.modal-window');
            if (!mw || !mw._setPlacement)
                return;
            mw._setPlacement(' with-placement ' + binding.value);
            const mf = mw.closest('.modal-wrapper');
            if (mf)
                mf.setAttribute('data-placement', binding.value);
        }
    };
    const dragDialogDirective = {
        mounted(el) {
            const mw = el.closest('.modal-window');
            if (!mw)
                return;
            const opts = {
                down: false,
                init: { x: 0, y: 0, cx: 0, cy: 0 },
                offset: { x: 0, y: 0 }
            };
            function onMouseDown(event) {
                opts.down = true;
                opts.offset.x = event.pageX;
                opts.offset.y = event.pageY;
                const cs = window.getComputedStyle(mw);
                opts.init.x = Number.parseFloat(cs.marginLeft);
                opts.init.y = Number.parseFloat(cs.marginTop);
                opts.init.cx = Number.parseFloat(cs.width);
                opts.init.cy = Number.parseFloat(cs.height);
                document.addEventListener('mouseup', onRelease, false);
                document.addEventListener('mousemove', onMouseMove, false);
            }
            function onRelease() {
                opts.down = false;
                document.removeEventListener('mouseup', onRelease);
                document.removeEventListener('mousemove', onMouseMove);
            }
            function onMouseMove(event) {
                if (!opts.down)
                    return;
                // flex centered window
                const dx = (event.pageX - opts.offset.x);
                const dy = (event.pageY - opts.offset.y);
                let mx = opts.init.x + dx;
                let my = opts.init.y + dy;
                // fit
                const maxX = window.innerWidth - opts.init.cx;
                if (mx < 0)
                    mx = 0;
                if (mx > maxX)
                    mx = maxX;
                if (my < 0)
                    my = 0;
                mw.style.marginLeft = mx + 'px';
                mw.style.marginTop = my + 'px';
            }
            el.addEventListener('mousedown', onMouseDown, false);
        }
    };
    platform.vocabulary.directive('drag-window', dragDialogDirective);
    platform.vocabulary.directive('modal-width', setWidthComponent);
    platform.vocabulary.directive('maximize', maximizeComponent);
    platform.vocabulary.directive('modal-placement', modalPlacementComponent);
    const modalComponent = vue.defineComponent({
        template: modalTemplate,
        props: {
            dialog: { type: Object, required: true }
        },
        data() {
            const eventBus = require$1('std:eventBus');
            // always need a new instance of function (modal stack)
            return {
                modalCreated: false,
                placement: '',
                keyUpHandler: function (event) {
                    // escape
                    if (event.which === 27) {
                        eventBus.$emit('modalClose', false);
                        event.stopPropagation();
                        event.preventDefault();
                    }
                }
            };
        },
        methods: {
            modalClose(result) {
                require$1('std:eventBus').$emit('modalClose', result);
            },
            loaded() {
                // include loading is complete
            },
            messageText() {
                return require$1('std:utils').text.sanitize(this.dialog.message);
            },
            tabPress(event) {
                const dialog = this.$refs.dialog;
                const activeInput = document.activeElement;
                const elems = Array.from(dialog.querySelectorAll('input:enabled, button:enabled, textarea:enabled, select:enabled, a:not([disabled])'))
                    .filter(el => el && (el.offsetLeft || el.offsetTop || el.offsetWidth || el.offsetHeight))
                    .map(el => { return { elem: el, ti: +(el.getAttribute('tabindex') || 0) || 0, active: el == activeInput }; })
                    .filter(el => el.ti !== -1)
                    .sort((e1, e2) => e1.ti == e2.ti ? 0 : e1.ti < e2.ti ? -1 : 1);
                if (!elems.length)
                    return;
                const d = event.shiftKey ? -1 : 1;
                const ai = elems.findIndex(x => x.active);
                let ni = ai + d;
                if (ni < 0)
                    ni = elems.length - 1;
                else if (ni >= elems.length)
                    ni = 0;
                elems[ni].elem.focus();
                event.preventDefault();
            },
            __modalRequery() {
                alert('requery yet not implemented');
            }
        },
        computed: {
            isInclude() {
                return !!this.dialog.url;
            },
            mwClass() {
                return this.placement + (this.modalCreated ? ' loaded' : '');
            },
            hasIcon() {
                return !!this.dialog.style;
            },
            title() {
                const locale = window.$$locale;
                // todo localization
                if (this.dialog.title)
                    return this.dialog.title;
                return this.dialog.style === 'confirm' ? locale.$Confirm :
                    this.dialog.style === 'info' ? locale.$Message : locale.$Error;
            },
            bodyClass() {
                return 'modal-body ' + (this.dialog.style || '');
            },
            iconClass() {
                let ico = this.dialog.style;
                if (ico === 'info')
                    ico = 'info-blue';
                return 'ico ico-' + ico;
            },
            hasList() {
                return this.dialog.list && this.dialog.list.length;
            },
            buttons() {
                const locale = window.$$locale;
                const okText = this.dialog.okText || locale.$Ok;
                const cancelText = this.dialog.cancelText || locale.$Cancel;
                if (this.dialog.buttons)
                    return this.dialog.buttons;
                else if (this.dialog.style === 'alert')
                    return [{ text: okText, result: true, tabindex: 1 }];
                else if (this.dialog.style === 'info')
                    return [{ text: okText, result: true, tabindex: 1 }];
                return [
                    { text: okText, result: true, tabindex: 2 },
                    { text: cancelText, result: false, tabindex: 1 }
                ];
            }
        },
        created() {
            document.addEventListener('keyup', this.keyUpHandler);
            const self = this;
            self.savedFocus = document.activeElement;
            if (self.savedFocus && self.savedFocus.blur) {
                self.savedFocus.blur();
            }
        },
        mounted() {
            this.$refs.dialog._setPlacement = placement => { this.placement = placement; };
            setTimeout(() => {
                this.modalCreated = true;
            }, 50); // same as shell
        },
        unmounted() {
            const self = this;
            if (self.savedFocus && self.savedFocus.focus)
                self.savedFocus.focus();
            document.removeEventListener('keyup', this.keyUpHandler);
        }
    });
    app.components['std:modal'] = modalComponent;

    // std:toastr (Net48 components/toastr.js), unchanged in behaviour: the toasts of the bus's 'toast'. Vue 3 renamed
    // a transition's start classes (list-enter is list-enter-from): the old names are given, so the CSS (Toastr.less)
    // stays as it is.
    const toastTemplate = `
<li class="toast" :class="toast.style">
	<i class="ico" :class="icoCssClass"></i>
	<span v-text="toast.text" />
</li>
`;
    const toastrTemplate = `
<div class="toastr-stack" >
	<transition-group name="list" tag="ul" enter-from-class="list-enter" leave-from-class="list-leave">
		<a2-toast v-for="(t, k) in items" :toast="t" :key="t.$index"></a2-toast>
	</transition-group>
</div>
`;
    const toastComponent = vue.defineComponent({
        template: toastTemplate,
        props: {
            toast: { type: Object, required: true }
        },
        computed: {
            icoCssClass() {
                switch (this.toast.style) {
                    case 'success': return 'ico-check';
                    case 'danger':
                    case 'error':
                        return 'ico-error-outline-nocolor';
                    case 'warning': return 'ico-warning-outline';
                    case 'info': return 'ico-info-outline';
                }
                return 'ico-dot';
            }
        }
    });
    const toastrComponent = vue.defineComponent({
        template: toastrTemplate,
        components: {
            'a2-toast': toastComponent
        },
        data() {
            return {
                items: [],
                currentIndex: 0
            };
        },
        methods: {
            showToast(toast) {
                toast.$index = ++this.currentIndex;
                this.items.unshift(toast);
                setTimeout(() => {
                    this.removeToast(toast.$index);
                }, toast.time || 2000);
            },
            removeToast(tstIndex) {
                const ix = this.items.findIndex(x => x.$index === tstIndex);
                if (ix === -1)
                    return;
                this.items.splice(ix, 1);
            }
        },
        created() {
            require$1('std:eventBus').$on('toast', this.showToast);
        }
    });
    app.components['std:toastr'] = toastrComponent;

    // a2-json-browser (Net48 components/browsejson.js), unchanged in behaviour: the debug pane's tree of the page's model,
    // each property with its value, objects and arrays expanded on a click; the spec properties ($valid, $dirty…) hidden
    // unless asked.
    // Vue 3: $children is gone: expandAll and clearExpanded walk the items by ref (the direct ones, as $children were).
    // read when used: std:utils comes up with the model, on its first require (after the locale)
    const du = () => require$1('std:utils').date;
    const sppArray = '$valid,$invalid,$dirty,$lock,$selected,$selectedIndex,$checked,$hasSelected,$hasChecked,$isEmpty,$permissions,$RowCount,$expanded,$collapsed,$level,$loaded,$names,$ids'
        .split(',');
    const specProps = new Set(sppArray);
    function getProps(root, skipSpec) {
        if (!root)
            return [];
        const ff = (p) => {
            if (skipSpec && specProps.has(p))
                return false;
            if (p.startsWith('_'))
                return false;
            const v = root[p];
            if (typeof v === 'function')
                return false;
            let c = v ? v.constructor : null;
            if (c)
                c = c.constructor;
            if (c && c.name === 'GeneratorFunction')
                return false;
            return true;
        };
        const fm = (p) => {
            const v = root[p];
            const isDate = v instanceof Date;
            const tof = typeof v;
            return {
                name: p,
                value: v,
                isObject: !isDate && tof === 'object' && !Array.isArray(v),
                isArray: Array.isArray(v),
                isDate: isDate,
                isString: tof === 'string'
            };
        };
        return Object.keys(root).filter(ff).map(fm);
    }
    // the items rendered with ref="item": the direct ones
    function itemsOf(vm) {
        const r = vm.$refs.item;
        return r ? (Array.isArray(r) ? r : [r]) : [];
    }
    const jsonItemTemplate = `
	<li @click.stop.prevent="toggle">
		<span class="jb-label">
			<span v-text="chevron" class="jb-chevron"/>
			<span class="jbp-overlay">
				<span v-text="root.name" class="jbp-name"/>:
				<span class="jbp-value" :class="valueClass">
					<span v-text="valueText" />
					<span v-if="isScalar" class="ico ico-edit jbp-edit" @click.stop.prevent="editValue"/>
				</span>
			</span>
		</span>
		<ul v-if="expanded">
			<a2-json-browser-item v-if="!root.isScalar" v-for="(itm, ix) in items" :key=ix :root="itm" :use-spec="useSpec" ref="item"/>
		</ul>
	</li>
`;
    const jsonTreeItem = vue.defineComponent({
        template: jsonItemTemplate,
        name: 'a2-json-browser-item',
        props: {
            root: Object,
            useSpec: Boolean
        },
        data() {
            return {
                expanded: false
            };
        },
        methods: {
            toggle() {
                if (this.rp.isString)
                    return;
                this.expanded = !this.expanded;
            },
            editValue() {
                // Net48: the parent's value taken, nothing done with it
            },
            expandAll(val) {
                if (this.rp.isString)
                    return;
                this.expanded = val;
                this.$nextTick(() => {
                    for (const c of itemsOf(this))
                        c.expandAll(val);
                });
            },
            clearExpanded() {
                this.expanded = false;
                for (const c of itemsOf(this))
                    c.clearExpanded();
            }
        },
        computed: {
            rp() {
                return this.root;
            },
            isScalar() {
                return !this.rp.isObject && !this.rp.isArray;
            },
            chevron() {
                //   - em-space
                let noExpand = this.isScalar || this.rp.isDate;
                if (this.rp.isObject && this.rp.value === null)
                    noExpand = true;
                return noExpand ? ' ' : this.expanded ? '⏷' : '⏵';
            },
            valueText() {
                const r = this.rp;
                if (r.isObject) {
                    if (!r.value)
                        return 'null';
                    return r.value.constructor.name; // "Object";
                }
                else if (r.isArray) {
                    let ename = '';
                    if (r.value && r.value._elem_)
                        ename = r.value._elem_.name;
                    return `${ename}Array(${r.value.length})`;
                }
                else if (r.isString)
                    return `"${r.value}"`;
                else if (r.isDate)
                    return du().isZero(r.value) ? 'null' : JSON.stringify(r.value);
                return r.value;
            },
            valueClass() {
                let cls = '';
                if (this.rp.isString)
                    cls += ' jbp-string';
                else if (this.rp.isObject || this.rp.isArray)
                    cls += ' jbp-object';
                return cls;
            },
            items() {
                return getProps(this.rp.value, !this.useSpec);
            }
        }
    });
    platform.vocabulary.component('a2-json-browser', vue.defineComponent({
        template: `
<ul class="a2-json-b">
	<a2-json-browser-item v-for="(itm, ix) in items" :key=ix :root="itm" :use-spec="useSpec" ref="item"/>
</ul>
`,
        components: {
            'a2-json-browser-item': jsonTreeItem
        },
        props: {
            root: Object,
            useSpec: Boolean
        },
        data() {
            return {
                expandFlag: false
            };
        },
        computed: {
            items() {
                return getProps(this.root, !this.useSpec);
            }
        },
        methods: {
            expandAll() {
                this.expandFlag = !this.expandFlag;
                for (const c of itemsOf(this))
                    c.expandAll(this.expandFlag);
            },
            clearExpanded() {
                this.expandFlag = false;
                for (const c of itemsOf(this))
                    c.clearExpanded();
            }
        }
    }));

    // a2-debug (Net48 components/debug.js), unchanged in behaviour: the debug panel of the shell (the data model of
    // the active page, the profiling of the server's requests). The model's tree is a2-json-browser (jsonbrowser.ts).
    const traceItem = vue.defineComponent({
        name: 'a2-trace-item',
        template: `
<div v-if="hasElem" class="trace-item-body">
	<span class="title" v-text="name"/><span class="badge" v-text="elem.length"/>
	<ul class="a2-debug-trace-item">
		<li v-for="itm in elem">
			<div class="rq-title"><span class="elapsed" v-text="itm.elapsed + ' ms'"/> <span v-text="itm.text"/></div>
		</li>
	</ul>
</div>`,
        props: {
            name: String,
            elem: Array
        },
        computed: {
            hasElem() {
                return !!(this.elem && this.elem.length);
            }
        }
    });
    platform.vocabulary.component('a2-debug', vue.defineComponent({
        template: `
<div class="debug-panel" v-if="paneVisible" :class="panelClass">
	<div class="debug-pane-header">
		<span class="debug-pane-title" v-text="title"></span>
		<a class="btn btn-close" @click.prevent="close">&#x2715</a>
	</div>
	<div class="toolbar">
		<button class="btn btn-tb" @click.prevent="refresh"><i class="ico ico-reload"></i> {{text('$Refresh')}}</button>
		<template v-if="modelVisible">
			<div class="divider"/>
			<label class="btn btn-tb btn-checkbox" :class="{checked: useSpec}"
				:title="text('$ShowSpecProps')">
				<input type="checkbox" v-model="useSpec"/>
				<i class="ico ico-list"/>
			</label>
			<button class="btn btn-tb" @click.prevent="expandAll"><i class="ico ico-arrow-sort"></i></button>
		</template>
		<div class="aligner"></div>
		<button class="btn btn-tb" @click.prevent="toggle"><i class="ico" :class="toggleIcon"></i></button>
	</div>
	<div class="debug-model debug-body" v-if="modelVisible">
		<a2-json-browser :root="modelRoot()" :use-spec="useSpec" ref="modelJson"/>
	</div>
	<div class="debug-trace debug-body" v-if="traceVisible">
		<ul class="a2-debug-trace">
			<li v-for="r in trace">
				<div class="rq-title"><span class="elapsed" v-text="r.elapsed + ' ms'"/> <span v-text="r.url" /></div>
				<a2-trace-item name="Sql" :elem="r.items.Sql"></a2-trace-item>
				<a2-trace-item name="Render" :elem="r.items.Render"></a2-trace-item>
				<a2-trace-item name="Report" :elem="r.items.Report"></a2-trace-item>
				<a2-trace-item name="Workflow" :elem="r.items.Workflow"></a2-trace-item>
				<a2-trace-item class="exception" name="Exceptions" :elem="r.items.Exception"></a2-trace-item>
			</li>
		</ul>
	</div>
</div>
`,
        components: {
            'a2-trace-item': traceItem
        },
        props: {
            modelVisible: Boolean,
            traceVisible: Boolean,
            modelStack: Array,
            counter: Number,
            close: Function
        },
        data() {
            return {
                trace: [],
                left: false,
                useSpec: false
            };
        },
        computed: {
            refreshCount() {
                return this.counter;
            },
            paneVisible() {
                return this.modelVisible || this.traceVisible;
            },
            title() {
                const locale = window.$$locale;
                return this.modelVisible ? locale.$DataModel
                    : this.traceVisible ? locale.$Profiling
                        : '';
            },
            traceView() {
                return this.traceVisible;
            },
            toggleIcon() {
                return this.left ? 'ico-pane-right' : 'ico-pane-left';
            },
            panelClass() {
                return this.left ? 'left' : 'right';
            }
        },
        methods: {
            modelRoot() {
                // method. not cached
                if (!this.modelVisible)
                    return {};
                if (this.modelStack.length)
                    return this.modelStack[0].$data;
                return {};
            },
            refresh() {
                if (this.modelVisible)
                    this.$forceUpdate();
                else if (this.traceVisible)
                    this.loadTrace();
            },
            expandAll() {
                if (!this.modelVisible)
                    return;
                const brw = this.$refs.modelJson;
                if (!brw)
                    return;
                brw.expandAll();
            },
            toggle() {
                this.left = !this.left;
            },
            loadTrace() {
                const root = window.$$rootUrl;
                const url = require$1('std:url').combine(root, '_shell/trace');
                // with skip events
                require$1('std:http').post(url, null, false, true).then((result) => {
                    this.trace.splice(0, this.trace.length);
                    if (!result)
                        return;
                    result.forEach((val) => {
                        this.trace.push(val);
                    });
                });
            },
            text(key) {
                return window.$$locale[key];
            }
        },
        watch: {
            refreshCount() {
                // dataModel stack changed
                const brw = this.$refs.modelJson;
                if (brw)
                    brw.clearExpanded();
                this.$forceUpdate();
            },
            traceView(newVal) {
                if (newVal)
                    this.loadTrace();
            }
        },
        created() {
            require$1('std:eventBus').$on('endRequest', (url) => {
                if (!url)
                    return;
                if (url.indexOf('/_shell/trace') !== -1)
                    return;
                if (!this.traceVisible)
                    return;
                this.loadTrace();
            });
        }
    }));

    // a2-mdi-header (A2v10.Core Scripts/appheader.js), unchanged in behaviour: the title or the logo, the slot (the
    // nav pane), the user's menu. The logo's <img> lost its end tag: Vue 3's compiler refuses one on a void element.
    platform.vocabulary.component('a2-mdi-header', vue.defineComponent({
        template: `
	<div class="mdi-header">
		<div class="app-logo" v-if="hasLogo">
			<img :src="logo">
		</div>
		<div v-else class="app-title" v-text=title></div>
		<div class="aligner"></div>
		<slot></slot>
		<div class="dropdown dir-down separate" v-dropdown>
			<button class="user-name" toggle :title="personName"><i class="ico ico-user"></i> 
				<span id="layout-person-name" class="person-name" v-text="personName"></span>
				<span class="caret"></span>
			</button>
			<div class="dropdown-menu menu down-left">
				<button v-if=hasProfile @click=profile tabindex="-1" class="dropdown-item">
					<i class="ico ico-user"></i> 
					<span v-text="profileText"></span>
				</button>
				<button v-if=hasLicense @click=license tabindex="-1" class="dropdown-item">
					<i class="ico ico-policy"></i>
					<span v-text="licenseText"></span>
				</button>
				<button @click=logout tabindex="-1" class="dropdown-item">
					<i class="ico ico-logout"></i> 
					<span v-text="locale.$Quit"></span>
				</button>
			</div>
		</div>
	</div>
		`,
        props: {
            title: String,
            subTitle: String,
            personName: String,
            hasProfile: Boolean,
            hasLicense: Boolean,
            profileText: String,
            licenseText: String,
            enableDark: Boolean,
            isDark: Boolean,
            logo: String
        },
        computed: {
            locale() { return window.$$locale; },
            hasLogo() { return !!this.logo; }
        },
        methods: {
            async logout() {
                const res = await require$1('std:http').post('/account/logout2');
                window.location.assign(`/account/${res.showLogOut ? 'loggedout' : 'login'}`);
            },
            profile() {
                require$1('std:eventBus').$emit('navigateto', { url: '/_profile/index/0' });
            },
            license() {
                const dlgData = { promise: null, rd: true, raw: true };
                require$1('std:eventBus').$emit('modal', '/viewlicense', dlgData);
            },
            async setTheme(theme) {
                const res = await fetch(`/account/darkmode?theme=${theme}`, { method: 'POST' });
                if (res.ok)
                    window.location.reload();
            }
        }
    }));

    // a2-mdi-navbar (A2v10.Core Scripts/navbar.js), unchanged in behaviour: the menu bar and its open menu. It asked
    // the shell to navigate by $parent.$emit('navigate'), an instance event Vue 3 dropped: the shell is injected.
    platform.vocabulary.component('a2-mdi-navbar', vue.defineComponent({
        template: `
<div class="mdi-navbar">
	<ul class="bar">
		<li v-for="m in menu" @click.stop.prevent=clickMenu(m) :title=m.Name :class="menuClass(m)"
			:role="menuRole(m)" :aria-expanded="m.Menu ? String(m === activeMenu) : null">
			<i class="ico" :class="menuIcon(m)"></i>
			<span v-text="m.Name" class="menu-text"></span>
		</li>
	</ul>
	<div class="mdi-menu" v-if="isMenuVisible">
		<div class="menu-title" v-text=activeMenu.Name></div>
		<ul :style="mdiMenuStyle" :class="mdiMenuClass">
			<li v-for="m in activeMenu.Menu" class="level-0" :style="lev0Style(m)">
				<span class="folder" v-text="m.Name"></span>
				<ul v-if="!!m.Menu">
					<li v-for="im in m.Menu" class="level-1" role="link" :aria-label="im.Name" @click.stop.prevent="clickSubMenu(im.Url, im.Name)">
						<span v-text="im.Name"></span>
						<button v-if="im.CreateUrl" class="btn-plus ico ico-plus-circle" 
							:title="im.CreateName" @click.stop.prevent="clickSubMenu(im.CreateUrl, im.CreateName)"></button>
					</li>
				</ul>
			</li>
		</ul>
	</div>
</div>
	`,
        inject: ['$shell'],
        props: {
            menu: Array,
            columns: Number
        },
        data() {
            return {
                activeMenu: null
            };
        },
        computed: {
            isMenuVisible() {
                return !!this.activeMenu;
            },
            mdiMenuClass() {
                return this.columns > 1 ? 'mdi-menu-grid' : '';
            },
            mdiMenuStyle() {
                if (this.columns > 1)
                    return { 'grid-template-columns': 'auto '.repeat(this.columns) };
                return {};
            }
        },
        methods: {
            clickMenu(m) {
                const am = this.activeMenu;
                require$1('std:eventBus').$emit('closeAllPopups');
                const shell = this.$shell;
                if (m.ClassName === 'grow')
                    return;
                if (!m.Menu) {
                    this.activeMenu = null;
                    shell.navigate({ title: m.Name, url: m.Url });
                }
                else if (am === m) {
                    this.activeMenu = null;
                }
                else {
                    this.activeMenu = m;
                }
            },
            clickSubMenu(url, title) {
                require$1('std:eventBus').$emit('closeAllPopups');
                const shell = this.$shell;
                this.activeMenu = null;
                if (url.startsWith('page:'))
                    shell.navigate({ title: title, url: url.substring(5) });
                else if (url.startsWith('dialog:')) {
                    const dlgData = { promise: null, rd: true, direct: true };
                    require$1('std:eventBus').$emit('modal', url.substring(7), dlgData);
                }
                else
                    alert('invalid menu url: ' + url);
            },
            menuClass(m) {
                return (m.ClassName ? m.ClassName : '') + ((m === this.activeMenu) ? ' active' : '');
            },
            menuIcon(m) {
                return 'ico-' + m.Icon;
            },
            menuRole(m) {
                if (m.ClassName === 'grow')
                    return 'presentation';
                return m.Menu ? 'button' : 'link';
            },
            lev0Style(m) {
                const s = {};
                if (m.Row > 0)
                    s['grid-row'] = '' + m.Row;
                if (m.Col > 0)
                    s['grid-column'] = '' + m.Col;
                return s;
            },
            __clickOutside() {
                this.activeMenu = null;
            }
        },
        mounted() {
            require$1('std:popup').registerPopup(this.$el);
            this.$el._close = this.__clickOutside;
        }
    }));

    // a2-document-title (Net48 components/doctitleplain.js, std:doctitle), unchanged in behaviour: Page.cs renders it for a
    // page's Title; it renders nothing and tells the shell the title (setdoctitle), at creation and on each change.
    // Net48's base.js gave it to every page as a local component; here it is the shell's word in the vocabulary.
    // The title goes with its page (the controller, injected as $page; $root is the shell here) for the shell to find the
    // page's tab: a page reloaded in a background tab named the active one.
    const eventBus = require$1('std:eventBus');
    platform.vocabulary.component('a2-document-title', vue.defineComponent({
        inject: ['$page'],
        render() {
            return null;
        },
        props: ['page-title'],
        watch: {
            pageTitle() {
                this.setTitle();
            }
        },
        methods: {
            setTitle() {
                eventBus.$emit('setdoctitle', this.pageTitle, this.$page);
            }
        },
        created() {
            this.setTitle();
        }
    }));

    // std:shellPlain (A2v10.Core Scripts/shell.js): the tabbed shell, unchanged in behaviour. A tab is a url; its page
    // is shown by a2-include, and the shell keeps the page (tab.root) to ask it ($isDirty, $close, __requery…).
    // For Vue 3: the shell provides itself as $shell (the navbar asked through $parent.$emit, an instance event
    // Vue 3 dropped); Vue.nextTick is nextTick; the custom option `store` (unused) is dropped. Its markup is the
    // server's (Default.tabbed.vue3.cshtml), compiled at start (index.ts).
    const MAX_OPENED_TABS = 10;
    let tabKey = 77;
    const tabUrlKey = (tab) => `${tab.url}:${tab.key}`;
    function getClosestLi(ev) {
        if (!ev.target)
            return null;
        return ev.target.closest('li');
    }
    function getTabUrl(tab) {
        if (!tab)
            return '';
        const host = `${window.location.protocol}//${window.location.host}`;
        const concatChar = tab.url.includes('?') ? '&' : '?';
        let encQuery = '';
        if (tab.query)
            encQuery = `${concatChar}_xq=${encodeURIComponent(tab.query)}`;
        return `${host}${tab.url}${encQuery}`;
    }
    function intersectLines(t, c) {
        let dx = 0;
        if (t.r > c.r)
            dx = c.r - t.l;
        else if (t.l < c.l)
            dx = t.r - c.l;
        return dx > 0;
    }
    const own = (vm) => vm;
    const shellPlain = vue.defineComponent({
        provide() {
            return { $shell: this };
        },
        data() {
            return {
                tabs: [],
                closedTabs: [],
                activeTab: null,
                maxUsed: 0,
                modals: [],
                modalRequeryUrl: '',
                traceEnabled: require$1('std:log').traceEnabled(),
                debugShowTrace: false,
                debugShowModel: false,
                dataCounter: 0,
                sidePaneUrl: '',
                tabPopupOpen: false,
                homePageTitle: '',
                homeRoot: null,
                homeLoaded: false,
                lockRoute: false,
                requestsCount: 0,
                contextTabKey: 0,
                newVersionAvailable: false,
                movedTab: null
            };
        },
        components: {
            'a2-modal': component('std:modal'),
            'a2-toastr': component('std:toastr')
        },
        computed: {
            modelStack() { return own(this).__dataStack__; },
            hasModals() { return this.modals.length > 0; },
            sidePaneVisible() { return !!this.sidePaneUrl; },
            storageKey() { const self = this; return `${self.appData.appId}_${self.appData.userId}_tabs`; },
            processing() { return !this.hasModals && this.requestsCount > 0; },
            canPopupClose() { return this.contextTabKey > 10; /* 10 - home */ },
            canPopupCloseRight() { return !!this.contextTabKey && this.tabs.some(v => v.key > this.contextTabKey); },
            canReopenClosed() { return this.closedTabs.length > 0; },
            hasModified() { return this.tabs.some(t => t.root && t.root.$isDirty); },
            maxTabWidth() { return `calc((100% - 50px) / ${this.tabs.length})`; }
        },
        methods: {
            replaceState(_tab) {
                //window.history.replaceState(null, null, tab ? tab.url : '/');
            },
            navigate(u1) {
                if (u1.url.indexOf('{genrandom}') >= 0) {
                    const randomString = Math.random().toString(36).substring(2);
                    u1.url = u1.url.replace('{genrandom}', randomString);
                }
                let tab = this.tabs.find(tab => tab.url == u1.url);
                if (!tab) {
                    let parentUrl = '';
                    if (this.activeTab)
                        parentUrl = this.activeTab.url || '';
                    tab = { title: u1.title, url: u1.url, query: u1.query || '', cnt: 1, o: this.tabs.length + 1, loaded: true, key: tabKey++, root: null, parentUrl: parentUrl, reload: 0, debug: false };
                    this.tabs.push(tab);
                    tab = this.tabs[this.tabs.length - 1]; // the reactive one
                    const cti = this.closedTabs.findIndex(t => t.url === u1.url);
                    if (cti >= 0)
                        this.closedTabs.splice(cti, 1);
                }
                if (tab.query !== u1.query) {
                    tab.query = u1.query;
                    tab.reload += 1;
                }
                tab.loaded = true;
                this.activeTab = tab;
                this.useTab(tab);
                if (this.tabs.length > MAX_OPENED_TABS) {
                    const mt = this.tabs.toSorted((a, b) => b.cnt - a.cnt);
                    if (mt.length) {
                        const ix = this.tabs.indexOf(mt[0]);
                        this.tabs.splice(ix, 1);
                    }
                }
                this.storeTabs();
            },
            navigateUrl(url, query) {
                this.navigate({ url: url, title: '', query: query || '' });
            },
            navigateTo(to) {
                this.navigate({ url: to.url, title: '' });
            },
            dummy() { },
            reloadApplication() {
                window.location.reload();
            },
            // The title comes with its page (the controller) and names the tab that holds that page, never the active one: a
            // page reloaded in a background tab (a parent requeried by its child's event) renamed the tab in front, for good
            // via storeTabs. The first title is sent at the page's creation, before tabLoadComplete binds the page, so a
            // title with no tab yet waits on the page (__docTitle__) and tabLoadComplete applies it.
            setDocTitle(title, root) {
                const tab = this.tabs.find(t => t.root === root);
                if (tab) {
                    tab.title = title;
                    this.storeTabs();
                    if (tab === this.activeTab)
                        document.title = title;
                }
                else if (root === this.homeRoot) {
                    this.homePageTitle = title;
                    if (!this.activeTab)
                        document.title = title;
                }
                else
                    root.__docTitle__ = title;
            },
            setNewId(route) {
                const tab = this.tabs.find(tab => tab.url === route.from);
                if (!tab)
                    return;
                this.lockRoute = true;
                tab.url = route.to;
                if (tab.root)
                    tab.root.__tabUrl__ = tabUrlKey(tab);
                vue.nextTick(() => {
                    this.lockRoute = false;
                });
                this.storeTabs();
            },
            async tabLoadError(url, err) {
                if (err)
                    err = err.replace('\\n', '\n');
                const tab = this.tabs.find(t => this.tabSource(t) === url);
                if (tab) {
                    if (err.indexOf('UI:') === 0)
                        await this._alert(err.substring(3));
                    else
                        alert(err);
                    if (tab.root && tab.root.$onError) {
                        tab.root.$onError();
                        return;
                    }
                    this.closeTab(tab);
                }
                else
                    alert(err);
            },
            // The tab is the one whose source was loaded (page.src is the include's source, tabSource), not the active one:
            // a background reload bound its page to the tab in front, and every lookup by root ($isDirty, close, requery,
            // events to the parent) then hit the wrong page.
            tabLoadComplete(page) {
                if (!page)
                    return;
                const root = page.root;
                if (page.src === '/_home/index/0')
                    this.homeRoot = root;
                else {
                    const tab = this.tabs.find(t => this.tabSource(t) === page.src);
                    if (!tab)
                        return;
                    this.replaceState(tab);
                    tab.root = root;
                    if (tab === this.activeTab)
                        document.title = tab.title;
                    if (root) {
                        root.__tabUrl__ = tabUrlKey(tab);
                        root.$store.commit('setroute', tab.url);
                    }
                }
                if (root && root.__docTitle__ !== undefined)
                    this.setDocTitle(root.__docTitle__, root);
            },
            isTabActive(tab) {
                return tab === this.activeTab;
            },
            isHomeActive() {
                return !this.activeTab;
            },
            clickTooltip(tab) {
                const url = getTabUrl(tab);
                navigator.clipboard.writeText(url);
            },
            tabTooltip(tab) {
                return `${tab.url}`;
            },
            fitText(t) {
                if (!t)
                    return 'untitled';
                return t.length > 30 ? t.substring(0, 30) + '…' : t;
            },
            tabTitle(tab) {
                let star = '';
                if (tab.root && tab.root.$isDirty)
                    star = '* ';
                return star + tab.title;
            },
            tabSource(tab) {
                return tab.loaded ? (tab.url + (tab.query || '')) : null;
            },
            homeSource() {
                return this.homeLoaded ? '/_home/index/0' : null;
            },
            useTab(tab) {
                this.tabs.filter(t => t != tab).forEach(t => t.cnt += 1);
                tab.cnt = 1;
                this.maxUsed = Math.max(...this.tabs.map(t => t.cnt));
            },
            selectHome(noStore) {
                this.homeLoaded = true;
                this.activeTab = null;
                document.title = this.homePageTitle;
                this.replaceState(null);
                if (noStore)
                    return;
                this.storeTabs();
            },
            selectTab(tab, noStore, ev) {
                require$1('std:eventBus').$emit('closeAllPopups');
                if (ev && ev.ctrlKey) {
                    tab.debug = true;
                    return;
                }
                tab.loaded = true;
                if (this.activeTab != tab)
                    this.useTab(tab);
                this.activeTab = tab;
                document.title = tab.title;
                this.replaceState(tab);
                if (noStore)
                    return;
                this.storeTabs();
            },
            reopenTab(tab) {
                require$1('std:eventBus').$emit('closeAllPopups');
                this.navigate(tab);
            },
            closeTabFromStore(state) {
                if (!state || !state.root)
                    return;
                const route = state.root.__tabUrl__;
                const tabIndex = this.tabs.findIndex(t => tabUrlKey(t) === route);
                if (tabIndex >= 0)
                    this.removeTab(tabIndex);
            },
            closeTab(tab) {
                require$1('std:eventBus').$emit('closeAllPopups');
                const tabIndex = this.tabs.indexOf(tab);
                if (tabIndex == -1)
                    return;
                if (tab.root && tab.root.$close)
                    tab.root.$close();
                else
                    this.removeTab(tabIndex);
            },
            removeTabs(ta) {
                if (!ta || !ta.length)
                    return;
                ta.forEach(tab => {
                    const ix = this.tabs.indexOf(tab);
                    if (ix == -1)
                        return;
                    const rt = this.tabs.splice(ix, 1);
                    if (rt.length) {
                        this.closedTabs.unshift(rt[0]);
                        if (this.closedTabs.length > MAX_OPENED_TABS)
                            this.closedTabs.pop();
                    }
                });
                if (!this.tabs.length)
                    this.selectHome(true);
                else {
                    const currentTab = this.tabs.find(t => t.key === this.contextTabKey);
                    if (this.activeTab !== currentTab)
                        this.selectTab(currentTab, true);
                }
                this._resortTabs();
                this.storeTabs();
            },
            removeTab(tabIndex) {
                const currentTab = this.tabs[tabIndex];
                const parent = this.tabs.find(t => t.url === currentTab.parentUrl);
                if (parent)
                    this.selectTab(parent, true);
                if (this.isTabActive(currentTab)) {
                    if (tabIndex > 0)
                        this.selectTab(this.tabs[tabIndex - 1], true);
                    else if (this.tabs.length > 1)
                        this.selectTab(this.tabs[tabIndex + 1], true);
                    else
                        this.selectHome(true);
                }
                const rt = this.tabs.splice(tabIndex, 1);
                if (rt.length) {
                    this.closedTabs.unshift(rt[0]);
                    if (this.closedTabs.length > MAX_OPENED_TABS)
                        this.closedTabs.pop();
                }
                this._resortTabs();
                this.storeTabs();
            },
            clearLocalStorage() {
                const keys = [];
                for (const f in window.localStorage) {
                    if (window.localStorage.hasOwnProperty(f) && f.endsWith('_tabs')) {
                        if (f != this.storageKey)
                            keys.push(f);
                    }
                }
                if (keys.length > 10)
                    keys.forEach(f => window.localStorage.removeItem(f));
            },
            storeTabs() {
                this.maxUsed = Math.max(...this.tabs.map(t => t.cnt));
                const mapTab = (t) => { return { title: t.title, url: t.url, cnt: t.cnt, query: t.query || '', parentUrl: t.parentUrl }; };
                const ix = this.tabs.indexOf(this.activeTab);
                const tabs = JSON.stringify({
                    index: ix,
                    tabs: this.tabs.map(mapTab),
                    closedTabs: this.closedTabs.map(mapTab)
                });
                window.localStorage.setItem(this.storageKey, tabs);
            },
            restoreTabs(path) {
                const tabs = window.localStorage.getItem(this.storageKey);
                if (!tabs) {
                    this.selectHome(true);
                    return;
                }
                try {
                    const elems = JSON.parse(tabs);
                    let ix = elems.index;
                    if (path !== '/') {
                        const f = elems.tabs.findIndex((t) => t.url === path);
                        if (f >= 0)
                            ix = f;
                    }
                    const len = elems.tabs.length;
                    for (let i = 0; i < len; i++) {
                        const t = elems.tabs[i];
                        const loaded = ix === i;
                        this.tabs.push({
                            title: t.title, url: t.url, query: t.query,
                            cnt: t.cnt || len - i - 1, o: i + 1, loaded, key: tabKey++, root: null, parentUrl: t.parentUrl, reload: 0, debug: false
                        });
                    }
                    for (let i = 0; i < elems.closedTabs.length; i++) {
                        const t = elems.closedTabs[i];
                        this.closedTabs.push({ title: t.title, url: t.url, query: t.query, cnt: 1, loaded: true, key: tabKey++ });
                    }
                    if (ix >= 0 && ix < this.tabs.length)
                        this.activeTab = this.tabs[ix];
                    else
                        this.selectHome(true);
                }
                catch (err) {
                    // a stored state that does not parse is dropped
                }
                this.maxUsed = Math.max(...this.tabs.map(t => t.cnt));
            },
            toggleTabPopup() {
                require$1('std:eventBus').$emit('closeAllPopups');
                this.tabPopupOpen = !this.tabPopupOpen;
            },
            // context menu
            tabsContextMenu(ev) {
                require$1('std:eventBus').$emit('closeAllPopups');
                this.contextTabKey = 0;
                const li = ev.target.closest('li');
                if (li)
                    this.contextTabKey = +(li.getAttribute('tab-key') || 0);
                const menu = document.querySelector('#ctx-tabs-popup');
                const br = menu.parentNode.getBoundingClientRect();
                const mw = 242; // menu width
                let lp = ev.clientX - br.left;
                if (lp + mw > br.right)
                    lp -= mw;
                const style = menu.style;
                style.top = (ev.clientY - br.top) + 'px';
                style.left = lp + 'px';
                menu.classList.add('show');
            },
            popupClose() {
                const t = this.tabs.find(t => t.key === this.contextTabKey);
                if (t)
                    this.closeTab(t);
            },
            copyTabUrl() {
                const t = this.tabs.find(t => t.key === this.contextTabKey);
                if (!t)
                    return;
                window.navigator.clipboard.writeText(getTabUrl(t));
                if (t.root && t.root.$toast)
                    t.root.$toast('URL copied to clipboard');
            },
            reopenClosedTab() {
                if (this.closedTabs.length <= 0)
                    return;
                const t = this.closedTabs[0];
                this.reopenTab(t);
            },
            _resortTabs() {
                const arr = this.tabs;
                arr.sort((a, b) => a.o - b.o);
                for (let i = 0; i < arr.length; i++)
                    arr[i].o = i + 1;
                this.storeTabs();
            },
            offsetLeft(t) {
                const mt = this.movedTab;
                if (!mt || mt.tab !== t)
                    return '0';
                return mt.pos + 'px';
            },
            isDragged(t) {
                const mt = this.movedTab;
                return !!mt && mt.tab === t;
            },
            willClose(t) {
                return this.tabs.length >= MAX_OPENED_TABS && t.cnt === this.maxUsed;
            },
            pointerDown(ev, t) {
                if (ev.target.closest('.close'))
                    return; // the close button is not a drag handle
                const li = getClosestLi(ev);
                if (!li)
                    return;
                ev.target.setPointerCapture(ev.pointerId);
                const cr = li.getBoundingClientRect();
                this.movedTab = { tab: t, x: ev.x - cr.left, l: cr.left, pos: 0 };
                own(this)._dragContext = { tabs: [], currentTab: -1, pointTab: -1, left: 0 };
            },
            pointerUp(ev) {
                if (!this.movedTab)
                    return;
                ev.target.releasePointerCapture(ev.pointerId);
                this.movedTab = null;
                own(this)._dragContext = null;
                this._resortTabs();
            },
            pointerMove(ev) {
                const mt = this.movedTab;
                if (!mt)
                    return;
                let offset = ev.x - mt.l - mt.x;
                mt.pos = offset;
                const li = getClosestLi(ev);
                if (!li)
                    return;
                const cr = li.getBoundingClientRect();
                const hw = cr.width / 4;
                if (Math.abs(offset) < hw)
                    return;
                this._createOrderedTabs();
                const testTab = { l: ev.x - mt.x, r: ev.x - mt.x + cr.width };
                if (!this._testOrderedTabs(testTab))
                    return;
                const nl = this._swapOrderedTabs(testTab);
                if (!nl)
                    return;
                mt.l = nl.l;
                offset = ev.x - mt.l - mt.x;
                mt.pos = offset;
            },
            _createOrderedTabs() {
                const dc = own(this)._dragContext;
                if (!dc)
                    return;
                if (dc.tabs.length)
                    return;
                if (!this.tabs.length)
                    return;
                const findAttr = (t) => {
                    return this.$refs.tab.find(el => el.getAttribute('tab-key') == '' + t.key);
                };
                const otabs = this.tabs.map(t => ({
                    tab: t,
                    ref: findAttr(t), w: 0
                }));
                const hcr = this.$refs.home.getBoundingClientRect();
                dc.left = hcr.right;
                for (let i = 0; i < otabs.length; i++) {
                    const t = otabs[i];
                    if (t.tab === this.movedTab.tab)
                        dc.currentTab = i;
                    const cr = t.ref.getBoundingClientRect();
                    t.w = cr.width;
                }
                dc.tabs = otabs;
                return otabs;
            },
            _testOrderedTabs(testTab) {
                const dc = own(this)._dragContext;
                if (!this.movedTab)
                    return false;
                const otabs = dc.tabs;
                if (!otabs || !otabs.length)
                    return false;
                let l = dc.left;
                for (let i = 0; i < otabs.length; i++) {
                    const t = otabs[i];
                    if (t.tab === this.movedTab.tab)
                        dc.currentTab = i;
                    if (intersectLines(testTab, { l, r: l + t.w })) {
                        dc.pointTab = i;
                    }
                    l += t.w;
                }
                return dc.currentTab != -1 &&
                    dc.pointTab != -1 &&
                    dc.currentTab != dc.pointTab;
            },
            _swapOrderedTabs(testTab) {
                const dc = own(this)._dragContext;
                if (!dc)
                    return;
                const tabs = dc.tabs;
                if (!tabs.length)
                    return;
                const tab1 = tabs[dc.currentTab];
                const tab2 = tabs[dc.pointTab];
                if (tab1 === tab2)
                    return;
                if (tab1.tab.o === tab2.tab.o)
                    return;
                const tmp = tab1.tab.o;
                tab1.tab.o = tab2.tab.o;
                tab2.tab.o = tmp;
                let l = dc.left;
                const neo = tabs.toSorted((a, b) => a.tab.o - b.tab.o);
                dc.tabs = neo;
                for (let i = 0; i < neo.length; i++) {
                    const t = neo[i];
                    if (l >= testTab.l) {
                        dc.pointTab = i;
                        return { l, i };
                    }
                    l += t.w;
                }
                return { l, i: neo.length };
            },
            popupCloseOther() {
                if (!this.contextTabKey)
                    return;
                const tabs = this.tabs.filter(t => t.key !== this.contextTabKey);
                this.removeTabs(tabs);
            },
            popupCloseRight() {
                if (!this.contextTabKey)
                    return;
                const tabs = this.tabs.filter(t => t.key > this.contextTabKey);
                this.removeTabs(tabs);
            },
            popupCloseAll() {
                this.selectHome(true);
                const tabs = this.tabs.filter(t => t.key > 10);
                this.removeTabs(tabs);
            },
            showModal(modal, prms) {
                const urlTools = require$1('std:url');
                const id = require$1('std:utils').getStringId(prms ? prms.data : null);
                const raw = prms && prms.raw;
                const direct = prms && prms.direct;
                const root = window.$$rootUrl;
                let url = urlTools.combine(root, '/_dialog', modal, id);
                if (raw)
                    url = urlTools.combine(root, modal, id);
                else if (direct)
                    url = urlTools.combine(root, '/_dialog', modal);
                url = component('std:store').replaceUrlQuery(url, prms.query);
                const dlg = { title: 'dialog', url: url, prms: prms.data, wrap: false, rd: prms.rd };
                dlg.promise = new Promise(function (resolve) {
                    dlg.resolve = resolve;
                });
                prms.promise = dlg.promise;
                this.modals.push(dlg);
                this.setupWrapper(this.modals[this.modals.length - 1]);
            },
            setupWrapper(dlg) {
                this.modalRequeryUrl = '';
                setTimeout(() => {
                    dlg.wrap = true;
                }, 50); // same as modal
            },
            _requery(vm, data) {
                if (!vm)
                    return;
                if (vm.__requery) {
                    vm.__requery();
                }
                if (!vm.__tabUrl__)
                    return;
                const t = this.tabs.find(t => tabUrlKey(t) === vm.__tabUrl__);
                if (!t)
                    return;
                const run = data ? data.Run : false;
                if (data)
                    data.Run = undefined;
                if (!t.loaded)
                    return;
                t.url = require$1('std:url').replaceUrlQuery(t.url, data);
                if (t.root)
                    t.root.__tabUrl__ = tabUrlKey(t);
                t.reload += run ? 7 : 1;
                this.storeTabs();
            },
            _isModalRequery(arg) {
                if (arg.url && this.modalRequeryUrl && this.modalRequeryUrl === arg.url)
                    arg.result = true;
            },
            _modalRequery(baseUrl) {
                const dlg = this._findRealDialog();
                if (!dlg)
                    return;
                const inst = dlg.instance; // include instance
                if (inst && inst.modalRequery) {
                    if (baseUrl)
                        dlg.url = baseUrl;
                    this.modalRequeryUrl = dlg.url;
                    inst.modalRequery();
                }
            },
            _modalSetAttribites(attr, instance) {
                if (!attr || !instance)
                    return;
                const dlg = this._findRealDialog();
                if (!dlg)
                    return;
                dlg.attrs = instance.__parseControllerAttributes(attr);
            },
            _modalCreated(instance) {
                // include instance!
                const dlg = this._findRealDialog();
                if (!dlg)
                    return;
                dlg.instance = instance;
            },
            _activeTabUrl(s) {
                if (!s)
                    return false;
                s.url = getTabUrl(this.activeTab);
                return true;
            },
            _eventModalClose(result) {
                if (!this.modals.length)
                    return;
                const dlg = this.modals[this.modals.length - 1];
                const closeImpl = (closeResult) => {
                    const dlg = this.modals.pop();
                    if (closeResult)
                        dlg.resolve(closeResult);
                };
                if (!dlg.attrs) {
                    closeImpl(result);
                    return;
                }
                if (dlg.attrs.alwaysOk)
                    result = true;
                if (dlg.attrs.canClose) {
                    const canResult = dlg.attrs.canClose();
                    if (canResult === true)
                        closeImpl(result);
                    else if (canResult && canResult.then) {
                        canResult.then(function (innerResult) {
                            if (innerResult === true)
                                closeImpl(result);
                            else if (innerResult) {
                                closeImpl(innerResult);
                            }
                        });
                    }
                    else if (canResult)
                        closeImpl(canResult);
                }
                else {
                    closeImpl(result);
                }
            },
            _eventModalCloseAll() {
                while (this.modals.length) {
                    const dlg = this.modals.pop();
                    dlg.resolve(false);
                }
            },
            _alert(msg) {
                const dlgData = {
                    promise: null, data: {
                        message: msg, style: 'alert'
                    }
                };
                this._eventConfirm(dlgData);
                return dlgData.promise;
            },
            _eventConfirm(prms) {
                const dlg = prms.data;
                dlg.wrap = false;
                dlg.promise = new Promise(function (resolve) {
                    dlg.resolve = resolve;
                });
                prms.promise = dlg.promise;
                this.modals.push(dlg);
                this.setupWrapper(this.modals[this.modals.length - 1]);
            },
            _pageReloaded(path) {
                if (!path)
                    return;
                const seg = path.split('?');
                if (seg.length < 2)
                    return;
                const tab = this.tabs.find(t => '/_page' + t.url === seg[0]);
                if (!tab)
                    return;
                let q = '';
                if (seg[1])
                    q = '?' + seg[1];
                if (tab.query === q)
                    return;
                this.lockRoute = true;
                tab.query = q;
                vue.nextTick(() => {
                    this.lockRoute = false;
                });
                this.storeTabs();
            },
            _eventToParentTab(ev) {
                const tab = this.tabs.find(t => t.root === ev.source);
                if (!tab || !tab.root || !tab.parentUrl)
                    return;
                const ptab = this.tabs.find(t => t.url === tab.parentUrl);
                if (ptab && ptab.root)
                    ptab.root.$data.$emit(ev.event, ev.data);
            },
            _findRealDialog() {
                // skip alerts, confirm, etc
                for (let i = this.modals.length - 1; i >= 0; --i) {
                    const md = this.modals[i];
                    if (md.rd) {
                        return md;
                    }
                }
                return null;
            },
            debugTrace() {
                if (!window.$$debug)
                    return;
                this.debugShowModel = false;
                this.debugShowTrace = !this.debugShowTrace;
            },
            debugModel() {
                if (!window.$$debug)
                    return;
                this.debugShowTrace = false;
                this.debugShowModel = !this.debugShowModel;
            },
            debugClose() {
                this.debugShowModel = false;
                this.debugShowTrace = false;
            },
            registerData(component, out) {
                const stack = own(this).__dataStack__;
                this.dataCounter += 1;
                if (component) {
                    if (stack.length > 0)
                        out.caller = stack[0];
                    stack.unshift(component);
                }
                else if (stack.length > 1)
                    stack.shift();
            },
            updateModelStack(root) {
                const stack = own(this).__dataStack__;
                if (stack.length > 0 && stack[0] === root)
                    return;
                if (!root || !root.$data)
                    return;
                stack.splice(0);
                stack.unshift(root);
                this.dataCounter += 1; // refresh
            },
            showSidePane(url) {
                if (!url) {
                    this.sidePaneUrl = '';
                }
                else {
                    const newurl = '/_page' + url;
                    if (this.sidePaneUrl === newurl)
                        this.sidePaneUrl = '';
                    else
                        this.sidePaneUrl = newurl;
                }
            },
            __clickOutside() {
                this.tabPopupOpen = false;
            }
        },
        watch: {
            traceEnabled(val) {
                require$1('std:log').enableTrace(val);
            },
            activeTab(newtab) {
                if (newtab && newtab.root)
                    this.updateModelStack(newtab.root);
                else
                    this.updateModelStack(this.homeRoot);
            }
        },
        mounted() {
            require$1('std:popup').registerPopup(this.$el);
            // home page here this.tabs.push({})
            this.$el._close = this.__clickOutside;
            this.clearLocalStorage();
            const menu = this.menu;
            if (!menu || !menu.length)
                this.selectHome(false); // store empty tabs
            else {
                this.restoreTabs(window.location.pathname);
                if (window.location.pathname !== '/') {
                    let p = window.location.pathname;
                    let q = '';
                    const usp = new URLSearchParams(window.location.search);
                    if (usp.has('_xq')) {
                        q = usp.get('_xq');
                        usp.delete('_xq');
                    }
                    window.history.replaceState(undefined, '', '/');
                    const sp = usp.toString();
                    if (sp)
                        p += '?' + sp;
                    // path = url + normal query, query from _xq!
                    this.navigateUrl(p, q);
                }
            }
        },
        created() {
            const eventBus = require$1('std:eventBus');
            const popup = require$1('std:popup');
            own(this).__dataStack__ = [];
            popup.startService();
            eventBus.$on('navigateto', this.navigateTo);
            eventBus.$on('setdoctitle', this.setDocTitle);
            eventBus.$on('setnewid', this.setNewId);
            eventBus.$on('closeAllPopups', popup.closeAll);
            eventBus.$on('modal', this.showModal);
            eventBus.$on('modalCreated', this._modalCreated);
            eventBus.$on('modalSetAttribites', this._modalSetAttribites);
            eventBus.$on('requery', this._requery);
            eventBus.$on('isModalRequery', this._isModalRequery);
            eventBus.$on('modalRequery', this._modalRequery);
            eventBus.$on('modalClose', this._eventModalClose);
            eventBus.$on('modalCloseAll', this._eventModalCloseAll);
            eventBus.$on('registerData', this.registerData);
            eventBus.$on('showSidePane', this.showSidePane);
            eventBus.$on('confirm', this._eventConfirm);
            eventBus.$on('closePlain', this.closeTabFromStore);
            eventBus.$on('pageReloaded', this._pageReloaded);
            eventBus.$on('toParentTab', this._eventToParentTab);
            eventBus.$on('activeTabUrl', this._activeTabUrl);
            eventBus.$on('closeAllTabs', this.popupCloseAll);
            eventBus.$on('beginRequest', () => {
                this.requestsCount += 1;
                window.__requestsCount__ = this.requestsCount;
            });
            eventBus.$on('endRequest', () => {
                this.requestsCount -= 1;
                window.__requestsCount__ = this.requestsCount;
            });
            eventBus.$on('checkVersion', (ver) => {
                const appData = this.appData;
                if (ver && appData && (ver.app !== appData.version || ver.module !== appData.moduleVersion))
                    this.newVersionAvailable = true;
            });
            require$1('std:signalR').startService();
            window.addEventListener('beforeunload', (ev) => {
                if (!this.hasModified)
                    return;
                ev.preventDefault();
                if (ev)
                    ev.returnValue = true;
                return true;
            });
        }
    });

    // The tabbed shell on Vue 3, delivered as a2v10-shell-tabbed.js after a2v10-core.js. Loading it registers its
    // components; start, called by the server's shell script (/_shell/script), creates the document's one app.
    app.components['std:shellPlain'] = shellPlain;
    // The shell's markup is the page's #shell, whole (its root carries v-cloak and classes): the template. Vue 3 renders
    // into a container and keeps it, so #shell is replaced by an element that the app renders #shell into; the container
    // generates no box (display: contents), and #shell is sized against body as it was (.mdi-shell: height 100%).
    // data: the shell's (Resources/shellPlain.js: version, menu, columns, title, subtitle, userState, isDebug, appData).
    function start(selector, data) {
        const host = document.querySelector(selector);
        if (!host)
            throw new Error(`shell: no element '${selector}' to start in`);
        const template = host.outerHTML;
        const container = document.createElement('div');
        container.style.display = 'contents';
        host.replaceWith(container);
        const app = vue.createApp({
            extends: shellPlain,
            data: () => data,
            template
        });
        platform.attach(app);
        app.mount(container);
    }

    exports.start = start;

})(this.a2v10.shell = this.a2v10.shell || {}, a2v10.platform, a2v10.platform.Vue);
//# sourceMappingURL=a2v10-shell-tabbed.js.map
