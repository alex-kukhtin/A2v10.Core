// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

// A collection of cards whose zones are columns of the collection. Decisions — design/cardlist.md.
// XAML CardList writes the widths as --card-columns on the root, the scroll box; the body inside is the grid,
// a card is a subgrid of it.

(function () {

	const utils = require('std:utils');

	// a click on a native control is its own; a XAML command stops its click itself (@click.stop)
	const OWN_CLICK = 'a, button, input, select, textarea, label, .card-details';

	// "expanded" is the card's own view state: no model flag, $selected untouched, arrows open nothing
	Vue.component('a2-card-list-item', {
		template: `<div class="a2-card" :class="{expanded, expandable}" @click="click"><slot :expanded="expanded"/></div>`,
		props: {
			expandable: Boolean
		},
		data() {
			return { expanded: false };
		},
		methods: {
			click(ev) {
				if (!this.expandable)
					return;
				// inside this card only: a CardList may sit in the details of another
				let own = ev.target.closest(OWN_CLICK);
				if (own && this.$el.contains(own))
					return;
				// the end of selecting text, not a click
				if (window.getSelection().toString())
					return;
				this.expanded = !this.expanded;
			}
		}
	});

	Vue.component('a2-card-list', {
		template: `
<div class="a2-card-list">
	<div class="card-list-body">
		<a2-card-list-item v-for="(item, ix) in itemsSource" :key="itemKey(item, ix)" :class="markClass(item)"
				:expandable="!!$scopedSlots.details" v-slot="{expanded}">
			<slot name="card" :item="item"/>
			<div class="card-details" v-if="expanded"><slot name="details" :item="item"/></div>
		</a2-card-list-item>
		<div class="list-empty" v-if="isEmpty"><slot name="empty"/></div>
	</div>
</div>
`,
		props: {
			itemsSource: Array,
			mark: String
		},
		computed: {
			isEmpty() {
				return this.itemsSource && this.itemsSource.length === 0;
			}
		},
		methods: {
			// by $id an open card stays with its record when the array reloads or reorders; an array is all with Id or all without
			itemKey(item, ix) {
				return utils.isDefined(item.$id) ? item.$id : ix;
			},
			markClass(item) {
				return this.mark ? utils.eval(item, this.mark) : null;
			}
		}
	});
})();
