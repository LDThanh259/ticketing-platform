import { useEffect, useState } from 'react';
import { useEditor, EditorContent } from '@tiptap/react';
import StarterKit from '@tiptap/starter-kit';
import { TextStyle } from '@tiptap/extension-text-style';
import { Color } from '@tiptap/extension-color';
import Underline from '@tiptap/extension-underline';
import TextAlign from '@tiptap/extension-text-align';

import {
  Bold as BoldIcon,
  Italic as ItalicIcon,
  Underline as UnderlineIcon,
  AlignLeft,
  AlignCenter,
  AlignRight,
  AlignJustify,
  List,
  ListOrdered,
  Ellipsis,
} from 'lucide-react';

const COLOR_OPTIONS = ['#ffffff', '#00b156', '#ef4444', '#eab308'];

interface Props {
  html: string;
  onChange?: (html: string) => void;
  readOnly?: boolean;
}

export default function EventDescription({ html, onChange, readOnly = true }: Props) {
  const [showFormatting, setShowFormatting] = useState(false);
  // Tiptap Editor setup
  const editor = useEditor({
    immediatelyRender: false,
    extensions: [
      StarterKit.configure({ link: false, underline: false, trailingNode: false }),
      TextStyle,
      Color,
      Underline,
      TextAlign.configure({ types: ['heading', 'paragraph'] }),
    ],
    content: html || '',
    shouldRerenderOnTransaction: true,
    editable: !readOnly,
    onUpdate: ({ editor }) => {
      onChange?.(editor.getHTML());
    },
    editorProps: {
      attributes: onChange
        ? {
            'aria-label': 'Giới thiệu sự kiện',
            role: 'textbox',
            'aria-multiline': 'true',
            class: 'ew-description',
          }
        : { class: 'ew-description', tabindex: '-1' },
    },
  });

  // Sync loaded description to editor when fetched asynchronously
  useEffect(() => {
    if (editor && !editor.isDestroyed && editor.getHTML() !== html) {
      editor.commands.setContent(html, { emitUpdate: false });
    }
  }, [editor, html]);

  // Sync readOnly state to editor
  useEffect(() => {
    if (editor && !editor.isDestroyed) {
      editor.setEditable(!readOnly, false);
    }
  }, [editor, readOnly]);

  if (!onChange) return <EditorContent editor={editor} />;
  return (
    <div className="ew-editor">
      {editor && (
        <div className="ew-toolbar" role="group" aria-label="Định dạng văn bản">
          {[
            {
              label: 'In đậm',
              icon: BoldIcon,
              active: editor.isActive('bold'),
              run: () => editor.chain().focus().toggleBold().run(),
            },
            {
              label: 'In nghiêng',
              icon: ItalicIcon,
              active: editor.isActive('italic'),
              run: () => editor.chain().focus().toggleItalic().run(),
            },
            {
              label: 'Gạch chân',
              icon: UnderlineIcon,
              active: editor.isActive('underline'),
              run: () => editor.chain().focus().toggleUnderline().run(),
            },
            {
              label: 'Danh sách',
              icon: List,
              active: editor.isActive('bulletList'),
              run: () => editor.chain().focus().toggleBulletList().run(),
            },
            {
              label: 'Danh sách đánh số',
              icon: ListOrdered,
              active: editor.isActive('orderedList'),
              run: () => editor.chain().focus().toggleOrderedList().run(),
            },
          ].map(({ label, icon: Icon, active, run }) => (
            <button
              type="button"
              key={label}
              aria-label={label}
              title={label}
              aria-pressed={active}
              onClick={run}
            >
              <Icon size={16} />
            </button>
          ))}
          <button
            type="button"
            aria-label="Thêm định dạng"
            aria-expanded={showFormatting}
            onClick={() => setShowFormatting((v) => !v)}
          >
            <Ellipsis size={18} />
          </button>
          {showFormatting && (
            <div className="ew-format">
              <select
                aria-label="Kiểu đoạn"
                value={
                  editor.isActive('heading', { level: 1 })
                    ? 'h1'
                    : editor.isActive('heading', { level: 2 })
                      ? 'h2'
                      : 'p'
                }
                onChange={(e) =>
                  e.target.value === 'p'
                    ? editor.chain().focus().setParagraph().run()
                    : editor
                        .chain()
                        .focus()
                        .setHeading({ level: e.target.value === 'h1' ? 1 : 2 })
                        .run()
                }
              >
                <option value="p">Đoạn văn</option>
                <option value="h1">Tiêu đề 1</option>
                <option value="h2">Tiêu đề 2</option>
              </select>
              {COLOR_OPTIONS.map((color) => (
                <button
                  type="button"
                  key={color}
                  onClick={() => editor.chain().focus().setColor(color).run()}
                  aria-label={'Màu chữ ' + color}
                >
                  <span style={{ backgroundColor: color }} />
                </button>
              ))}
              {(
                [
                  ['left', 'Căn trái', AlignLeft],
                  ['center', 'Căn giữa', AlignCenter],
                  ['right', 'Căn phải', AlignRight],
                  ['justify', 'Căn đều', AlignJustify],
                ] as const
              ).map(([align, label, Icon]) => (
                <button
                  type="button"
                  key={align}
                  aria-label={label}
                  aria-pressed={editor.isActive({ textAlign: align })}
                  onClick={() => editor.chain().focus().setTextAlign(align).run()}
                >
                  <Icon size={16} />
                </button>
              ))}
            </div>
          )}
        </div>
      )}
      <EditorContent editor={editor} />
    </div>
  );
}
