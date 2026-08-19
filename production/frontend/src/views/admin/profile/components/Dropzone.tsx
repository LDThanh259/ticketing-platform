import { useRef, useState } from 'react';

export function Dropzone() {
  const [dragOver, setDragOver] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);

  return (
    <div
      className={['ui-dropzone', dragOver ? 'ui-dropzone-over' : ''].filter(Boolean).join(' ')}
      onClick={() => inputRef.current?.click()}
      onDragOver={(event) => {
        event.preventDefault();
        setDragOver(true);
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={(event) => {
        event.preventDefault();
        setDragOver(false);
      }}
    >
      <input
        ref={inputRef}
        type="file"
        style={{ display: 'none' }}
        onChange={(event) => {
          const file = event.target.files?.[0];
          if (file) alert(`Selected file: ${file.name}`);
        }}
      />
      <span className="ui-dropzone-icon" aria-hidden="true">
        📤
      </span>
      <strong>Upload Files</strong>
      <span>PNG, JPG, GIF up to 10MB</span>
    </div>
  );
}
