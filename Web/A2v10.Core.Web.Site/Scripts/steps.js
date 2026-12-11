// Copyright © 2026 Oleksandr Kukhtin. All rights reserved.

// A line of stages, horizontal or vertical. Decisions — design/steps.md.
// XAML Steps writes the orientation as the root's class; the step's content is the slot "step",
// its flags done/current/pending are slot values beside the item. Display only: no click.

(function () {

	Vue.component('a2-steps', {
		template: `
<ul class="a2-steps">
	<li v-for="(item, ix) in itemsSource" :key="ix" class="step" :class="stateOf(ix)">
		<span class="step-marker"></span>
		<div class="step-content">
			<slot name="step" :item="item" :done="ix < current" :current="ix === current" :pending="isPending(ix)"/>
		</div>
	</li>
</ul>
`,
		props: {
			itemsSource: Array,
			// a reference (compared by $id) or a bare key
			value: [Object, String, Number]
		},
		computed: {
			// the index of the current step; -1 when Value is empty or not in the set: then every step is pending
			current() {
				let v = this.value;
				if (v === null || v === undefined || !this.itemsSource)
					return -1;
				let key = typeof v === 'object' ? v.$id : v;
				if (key === null || key === undefined)
					return -1;
				return this.itemsSource.findIndex(s => s.$id === key);
			}
		},
		methods: {
			isPending(ix) {
				return this.current < 0 || ix > this.current;
			},
			stateOf(ix) {
				return this.isPending(ix) ? 'pending' : ix === this.current ? 'current' : 'done';
			}
		}
	});
})();
