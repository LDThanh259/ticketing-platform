// =====================================================================================
// Trạng thái tối thiểu cần sống sót qua redirect ra ngoài (VNPay/PayPal).
//
// CHỈ lưu resource id — KHÔNG lưu tên/email/điện thoại buyer, không lưu token,
// không lưu `actorId`. Đây là điều kiện để có thể đọc lại `GET /api/booking/orders/{id}`
// sau khi quay về; nếu không có thì buyer được hướng dẫn chọn lại từ đầu.
//
// sessionStorage (không phải localStorage) để dữ liệu tự biến mất khi đóng tab và
// không rò sang phiên khác trên cùng máy. `setup.ts` đã clear sau mỗi test.
// =====================================================================================

const HOLD_KEY = 'ticketing.checkout.hold';
const ORDER_KEY = 'ticketing.checkout.order';
const PAYPAL_RETURN_KEY = 'ticketing.checkout.paypal-return';

export interface HoldPointer {
  holdId: string;
  showId: string;
  eventId: string;
}

export interface OrderPointer {
  orderId: string;
  holdId: string;
}

export interface PayPalReturnPointer {
  holdId: string;
  cancelled: boolean;
  captureStatus?: string;
  captureError?: string;
}

function read<T>(key: string): T | null {
  try {
    const raw = window.sessionStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

function write(key: string, value: unknown): void {
  try {
    window.sessionStorage.setItem(key, JSON.stringify(value));
  } catch {
    // Private mode / hết quota: chỉ mất khả năng khôi phục qua redirect, không chặn luồng chính.
  }
}

function clear(key: string): void {
  try {
    window.sessionStorage.removeItem(key);
  } catch {
    /* ignore */
  }
}

export const checkoutStorage = {
  rememberHold(pointer: HoldPointer) {
    write(HOLD_KEY, pointer);
  },
  hold(): HoldPointer | null {
    return read<HoldPointer>(HOLD_KEY);
  },
  forgetHold() {
    clear(HOLD_KEY);
  },
  rememberOrder(pointer: OrderPointer) {
    write(ORDER_KEY, pointer);
  },
  order(): OrderPointer | null {
    return read<OrderPointer>(ORDER_KEY);
  },
  forgetOrder() {
    clear(ORDER_KEY);
  },
  rememberPayPalReturn(pointer: PayPalReturnPointer) {
    write(PAYPAL_RETURN_KEY, pointer);
  },
  paypalReturn(holdId: string): PayPalReturnPointer | null {
    const pointer = read<PayPalReturnPointer>(PAYPAL_RETURN_KEY);
    return pointer?.holdId === holdId ? pointer : null;
  },
  forgetPayPalReturn() {
    clear(PAYPAL_RETURN_KEY);
  },
};
