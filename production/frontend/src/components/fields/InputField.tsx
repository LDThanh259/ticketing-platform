import { useId } from 'react';
import type { InputHTMLAttributes } from 'react';

export interface InputFieldProps extends InputHTMLAttributes<HTMLInputElement> {
  label: string;
  hint?: string;
}

export function InputField({ label, hint, id, className, ...rest }: InputFieldProps) {
  const autoId = useId();
  const inputId = id ?? autoId;
  return (
    <div className="form-group">
      <label className="form-label" htmlFor={inputId}>
        {label}
      </label>
      <input
        id={inputId}
        className={['form-input', className ?? ''].filter(Boolean).join(' ')}
        {...rest}
      />
      {hint ? <span className="form-hint">{hint}</span> : null}
    </div>
  );
}
