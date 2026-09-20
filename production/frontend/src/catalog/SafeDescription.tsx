import { createElement, useMemo, type ReactNode } from 'react';

// Rebuild formatting as React nodes: no API attributes, URLs, styles or raw HTML
// reach the live DOM, even for legacy descriptions not sanitized by the server.
const formatting = new Set(['p', 'br', 'strong', 'b', 'em', 'i', 'u', 's', 'ul', 'ol', 'li', 'blockquote', 'h2', 'h3', 'h4']);
const discard = new Set(['script', 'style', 'iframe', 'object', 'embed', 'svg', 'math', 'template']);

export function SafeDescription({ value }: { value: string }) {
  const content = useMemo(() => {
    const doc = new DOMParser().parseFromString(value, 'text/html');
    function render(node: Node, key: number): ReactNode {
      if (node.nodeType === Node.TEXT_NODE) return node.textContent;
      if (node.nodeType !== Node.ELEMENT_NODE) return null;
      const tag = (node as Element).localName;
      if (discard.has(tag)) return null;
      const children = Array.from(node.childNodes, render);
      return formatting.has(tag)
        ? createElement(tag, { key }, ...(tag === 'br' ? [] : children))
        : children;
    }
    return Array.from(doc.body.childNodes, render);
  }, [value]);
  return <div className="prose prose-invert max-w-none whitespace-pre-wrap text-sm leading-relaxed">{content}</div>;
}
