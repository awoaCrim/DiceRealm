// dom.js — 无依赖 DOM 工具。绝不使用 innerHTML / 内联 style（父级 CSP: script-src 'self'; style-src 'self'）。
// 所有不可信内容一律经 textContent 进入文档。

import {attachDialogDrag} from './dialog-drag.js';
import {proseText} from './rule-labels.js';

// Attributes a player reads.
const READ = new Set(['title', 'aria-label', 'placeholder', 'alt']);
/** What an element shows in full; '' when any of it is cut off. */
export function legible(el){
  const cut=node=>node.scrollWidth>node.clientWidth+1&&getComputedStyle(node).overflowX!=='visible'||node.scrollHeight>node.clientHeight+1&&getComputedStyle(node).overflowY!=='visible';
  if(!el?.textContent||[el,...el.querySelectorAll('*')].some(node=>node.clientWidth&&cut(node)))return '';
  return squeezed([...el.childNodes].filter(n=>!n.classList?.contains('sr-only')).map(n=>n.textContent).join(''));
}
export const squeezed=text=>String(text||'').replace(/\s+/g,'');
/** Whether the last press was a finger's: it rests on nothing, so what a pointer would be told by hovering, a tap tells. */
let finger=false;
globalThis.document?.addEventListener?.('pointerdown',event=>{finger=event.pointerType==='touch';},{capture:true,passive:true});
export const touching=()=>finger;
/** Words as somebody said or typed them: shown exactly so. */
export const spoken = text => document.createTextNode(String(text));

export function h(tag, attrs = {}, ...children) {
  let el;
  if (tag.includes('#') || (tag.includes('.') && !tag.includes(' '))) {
    // 支持 h3#id.clsA.clsB 简写
    const [base, ...rest] = tag.split(/(?=[#.])/);
    el = document.createElement(base || 'div');
    for (const part of rest) {
      if (part[0] === '#') el.id = part.slice(1);
      else if (part[0] === '.' && part.length > 1) el.classList.add(part.slice(1));
    }
  } else {
    el = document.createElement(tag);
  }
  for (const [k, v] of Object.entries(attrs ?? {})) {
    if (v == null || v === false) continue;
    if (k === 'class') el.className += ' ' + v;
    else if (k === 'text') el.textContent = proseText(v);
    else if (k === 'value') el.value = String(v);
    else if (k === 'checked') el.checked = true;
    else if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2), v);
    else el.setAttribute(k, v === true ? '' : READ.has(k) ? proseText(v) : String(v));
  }
  add(el, children);
  return el;
}
export function add(el, children) {
  for (const c of children.flat(4)) {
    if (c == null || c === false) continue;
    el.appendChild(typeof c === 'object' && c.nodeType ? c : document.createTextNode(proseText(c)));
  }
  return el;
}

// —— 展示辅助（纯文本，安全）——
/** 首个字素（含 emoji 组合），用于印章式姓名首字。 */
export const initial = (name, fallback = '？') => {
  const text = String(name ?? '');
  const first = globalThis.Intl?.Segmenter ? [...new Intl.Segmenter('zh', { granularity: 'grapheme' }).segment(text)][0]?.segment : [...text][0];
  return first || fallback;
};
/** 叙事流右侧的时刻（HH:MM）；完整时间放在 title。 */
export const fmtTime = (iso) => { const date = iso ? new Date(iso) : null; return date && !Number.isNaN(date.getTime()) ? date.toLocaleString('zh-CN', { hour12: false }) : '—'; };

/** 数字与带正负号的加值；缺值一律写「—」。 */
export const number = value => Number.isFinite(value) ? String(value) : '—';
export const signed = value => Number.isFinite(value) ? (value >= 0 ? '+' : '−') + Math.abs(value) : '—';
/** 一行文字：去掉换行与制表符。 */
export const oneLine = value => String(value || '').replace(/[\r\n\t]/g, ' ').trim();

/** 表单项：标签在上，控件在下；控件没有自己的名字时用标签命名。 */
export function field(label, control) {
  if (!control.hasAttribute('aria-label')) control.setAttribute('aria-label', label);
  return h('label.f', {}, h('span', {}, label), control);
}
/** 下拉选择：[[值, 文字], …]，可给当前值。 */
export function choice(pairs, selected) {
  const select = h('select', {}, ...pairs.map(([value, text]) => h('option', { value }, text)));
  if (selected !== undefined) select.value = String(selected ?? '');
  return select;
}
/** 复制按钮：点后短暂显示结果，再恢复原文字。 */
export function copyButton(label, text, { primary = false } = {}) {
  const button = h('button.btn' + (primary ? '.btn-primary' : '.btn-ghost'), { type: 'button', onclick: async () => {
    try { await navigator.clipboard.writeText(text); button.textContent = '已复制'; } catch { button.textContent = '复制失败'; }
    setTimeout(() => { button.textContent = label; }, 2400);
  } }, label);
  return button;
}
/** SVG 元素。 */
export function svgNode(tag, attrs = {}, text = '') {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [key, value] of Object.entries(attrs)) node.setAttribute(key, String(value));
  if (text) node.textContent = text;
  return node;
}

export function card(title, hint, ...body) {
  return h('section.card', {},
    title ? h('h3', {}, title, hint ? h('span.hint', {}, ` ${hint}`) : null) : null,
    body);
}
// Every page opens with the same head: title and the page's
// own actions on the right. Refreshing lives in the top bar, not in each head.
export function pageHead(title, ...actions) {
  const list = actions.flat().filter(Boolean);
  return h('div.view-head', {},
    h('div.view-heading', {}, h('h1.view-title', {}, title)),
    list.length ? h('div.view-actions', {}, list) : null);
}
export function kv(pairs) {
  return h('dl.kv', {}, pairs.filter(Boolean).flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, v)]));
}
export function errorBox(msg) { return msg ? h('div.error-box', { role: 'alert' }, msg) : null; }

/** Hands a Blob to the browser's download; the object URL outlives slow save dialogs. */
export function downloadBlob(name, blob) {
  const url = URL.createObjectURL(blob), link = h('a', { href: url, download: name });
  document.body.append(link); link.click(); link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
}
export function downloadJson(name, value) {
  downloadBlob(name, new Blob([JSON.stringify(value, null, 2) + '\n'], { type: 'application/json' }));
}

/** 退出当前显示层；不替代业务取消、放弃或停止。 */
export function closeButton(label, close) {
  return h('button.btn.btn-ghost.close-button', {
    type: 'button', 'aria-label': label, title: label, onclick: close
  }, '×');
}

/** Compact secondary action with a visible glyph and an accessible name. */
export function iconButton(label, glyph, attrs = {}) {
  return h('button.icon-button', {type:'button', 'aria-label':label, title:label, ...attrs},
    h('span', {'aria-hidden':'true'}, glyph));
}

let dialogSequence = 0;
/** 显式确认对话框（付费/破坏性操作必经）。只有确认按钮返回 true。 */
export function confirmDialog({ title, lines = [], confirmText = '确认发起', danger = false }) {
  return new Promise(resolve => {
    let accepted = false;
    const opener=document.activeElement;
    const titleId = 'workbench-modal-title-' + (++dialogSequence);
    const close = closeButton('关闭确认', () => dlg.close());
    close.setAttribute('autofocus', '');
    const dlg = h('dialog.modal', { 'aria-labelledby': titleId },
      h('div.modal-head', {}, h('h3', {id: titleId}, title), close),
      h('div.workspace-dialog-body', {},
        h('div.small', {}, lines.map(line => h('p', {}, line))),
        h('div.btn-row', {},
          h('button.btn.' + (danger ? 'btn-danger' : 'btn-primary'), { type: 'button', onclick: () => { accepted = true; dlg.close(); } }, confirmText))));
    document.body.appendChild(dlg);
    dlg.addEventListener('close', () => { dlg.remove(); if(opener?.isConnected)opener.focus(); resolve(accepted); }, { once: true });
    attachDialogDrag(dlg);dlg.showModal();
  });
}
