// Who someone at the table is and how they stand: the card over the party and the turn order, and all that a player
// reads of a teammate.
import {h} from '../dom.js';
import {wordGlyph} from '../glyphs.js';

export const memberLines=m=>[h('p.pl-hc-name',{},m.name,m.self?h('span.pl-m-you',{},'你'):null),
  m.card.sub?h('p.pl-hc-sub',{},m.card.sub):null,
  h('dl.pl-hc-rows',{},...m.card.rows.flatMap(([label,value])=>[h('dt',{},label),h('dd',{},value)])),
  m.tags.length?h('p.pl-tags',{},...m.tags.map(t=>h('span.pl-tag',{},wordGlyph(t,'',m.marks?.[t]?.sign),t))):null,
  m.card.hint?h('p.pl-hc-hint',{},m.card.hint):null].filter(Boolean);
