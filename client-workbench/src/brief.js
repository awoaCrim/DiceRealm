// The adventure's own brief: who hired the party, the pay, the load, the road. Read before play begins and in the journal after.
import {h} from './dom.js';
export const briefRows=brief=>h('dl.brief',{},...brief.flatMap(b=>[h('dt',{},b.label),h('dd',{},b.text)]));
