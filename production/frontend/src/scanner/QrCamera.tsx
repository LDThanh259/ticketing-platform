import { useEffect, useRef } from 'react';
import { BrowserQRCodeReader } from '@zxing/browser';
import { CameraOff } from 'lucide-react';

interface QrCameraProps {
  onCode: (value: string) => void;
  onError: (message: string) => void;
  onClose: () => void;
}

export function QrCamera({ onCode, onError, onClose }: QrCameraProps) {
  const videoRef = useRef<HTMLVideoElement>(null);
  const onCodeRef = useRef(onCode);
  const onErrorRef = useRef(onError);
  const onCloseRef = useRef(onClose);

  onCodeRef.current = onCode;
  onErrorRef.current = onError;
  onCloseRef.current = onClose;

  useEffect(() => {
    const video = videoRef.current;
    if (!video) return;

    let stopped = false;
    let delivered = false;
    let stopScanner: (() => void) | undefined;
    const reader = new BrowserQRCodeReader();
    const stopWhenHidden = () => {
      if (!document.hidden || stopped) return;
      stopped = true;
      stopScanner?.();
      onCloseRef.current();
    };
    document.addEventListener('visibilitychange', stopWhenHidden);

    reader
      .decodeFromVideoDevice(undefined, video, (result) => {
        if (!result || delivered || stopped) return;
        delivered = true;
        stopScanner?.();
        onCodeRef.current(result.getText());
      })
      .then((controls) => {
        stopScanner = () => {
          void controls.stop();
        };
        if (stopped || delivered) stopScanner();
      })
      .catch((error: unknown) => {
        if (stopped) return;
        if (error instanceof DOMException && error.name === 'NotAllowedError') {
          onErrorRef.current(
            'Chưa được cấp quyền camera. Hãy cho phép camera trong cài đặt ứng dụng rồi thử lại.'
          );
        } else if (error instanceof DOMException && error.name === 'NotFoundError') {
          onErrorRef.current('Không tìm thấy camera trên thiết bị này.');
        } else {
          onErrorRef.current(
            'Không mở được camera. Kiểm tra quyền camera và kết nối bảo mật rồi thử lại.'
          );
        }
      });

    return () => {
      stopped = true;
      document.removeEventListener('visibilitychange', stopWhenHidden);
      stopScanner?.();
    };
  }, []);

  return (
    <section className="scanner-camera" aria-label="Camera quét mã QR">
      <div className="scanner-video-frame">
        <video ref={videoRef} muted playsInline aria-hidden="true" />
        <div className="scanner-aim" aria-hidden="true">
          <span />
        </div>
      </div>
      <div className="scanner-camera-controls">
        <p>Giữ mã QR trong khung để quét tự động.</p>
        <button type="button" className="scanner-secondary" onClick={onClose}>
          <CameraOff size={18} aria-hidden="true" />
          Đóng camera
        </button>
      </div>
    </section>
  );
}
