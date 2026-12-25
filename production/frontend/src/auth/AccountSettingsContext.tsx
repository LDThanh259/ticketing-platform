import { createContext, useContext, useEffect, useState } from 'react';
import type { ReactNode } from 'react';

const accountMessages = {
  vi: {
    common: {
      account: 'Cài đặt tài khoản', profile: 'Hồ sơ', security: 'Bảo mật', devices: 'Thiết bị đăng nhập',
      tickets: 'Vé của tôi', comingSoon: 'Sắp có', purchases: 'Mua vé', pending: 'Đơn đang chờ', accountGroup: 'Tài khoản',
      signOut: 'Đăng xuất', cancel: 'Hủy', close: 'Đóng', back: 'Quay lại',
      save: 'Lưu thay đổi', saving: 'Đang lưu…', loading: 'Đang tải…', retry: 'Thử lại',
      copy: 'Sao chép', copied: 'Đã sao chép', download: 'Tải .txt', confirm: 'Xác nhận',
      unsaved: 'Bạn có thay đổi chưa lưu. Rời khỏi trang này?',
    },
    layout: {
      language: 'Ngôn ngữ', vietnamese: 'Tiếng Việt', english: 'English',
      devicesDisabled: 'Quản lý thiết bị sẽ sớm khả dụng.',
    },
    profile: {
      eyebrow: 'TÀI KHOẢN TICKETBOX', title: 'Hồ sơ cá nhân',
      description: 'Quản lý thông tin hiển thị trên tài khoản của bạn.',
      accountType: 'Tài khoản người dùng', fallbackName: 'Thành viên Ticketbox', changeAvatar: 'Đổi ảnh', avatarSoon: 'Tải ảnh đại diện sẽ sớm khả dụng.',
      detailsTitle: 'Thông tin cá nhân', name: 'Tên hiển thị', nameHint: 'Tên này sẽ xuất hiện trên hồ sơ của bạn.',
      email: 'Email đăng nhập', emailHint: 'Email không thể thay đổi tại đây.', emailUnavailable: 'Chưa có email', emailLoadError: 'Không tải được',
      nameRequired: 'Tên hiển thị cần ít nhất 2 ký tự.', nameTooLong: 'Tên hiển thị tối đa 50 ký tự.',
      saveSuccess: 'Đã cập nhật hồ sơ.', saveError: 'Không thể cập nhật hồ sơ. Vui lòng thử lại.',
      loadError: 'Không tải được hồ sơ tài khoản.', conflict: 'Hồ sơ đã được cập nhật ở nơi khác. Tải lại thông tin mới nhất.',
      discard: 'Hủy thay đổi',
    },
    security: {
      eyebrow: 'BẢO VỆ TÀI KHOẢN', title: 'Bảo mật', description: 'Quản lý mật khẩu và xác thực hai bước.',
      password: 'Mật khẩu', passwordDescription: 'Đổi mật khẩu để bảo vệ tài khoản.',
      lastChanged: 'Đổi lần cuối', unknownDate: 'Chưa có thông tin', changePassword: 'Đổi mật khẩu',
      twoFactor: 'Xác thực hai bước', twoFactorDescription: 'Tăng cường bảo vệ bằng ứng dụng xác thực.',
      enabled: 'Đang bật', disabled: 'Chưa bật', manage: 'Quản lý', enable: 'Bật xác thực hai bước',
      devicesDescription: 'Xem và đăng xuất khỏi các thiết bị đang đăng nhập.',
      signInGroup: 'Đăng nhập', signInGroupDescription: 'Cách bạn xác minh mỗi khi đăng nhập Ticketbox.',
      dangerTitle: 'Vùng nguy hiểm', deleteAccount: 'Xóa tài khoản', deleteUnavailable: 'Tính năng này chưa khả dụng.',
      statusLoading: 'Đang tải trạng thái…', statusError: 'Không tải được trạng thái xác thực hai bước.',
      rateLimit: 'Bạn đã gửi quá nhiều yêu cầu. Vui lòng chờ rồi thử lại.',
    },
    password: {
      title: 'Đổi mật khẩu', description: 'Dùng mật khẩu riêng, khó đoán để bảo vệ tài khoản.',
      current: 'Mật khẩu hiện tại', next: 'Mật khẩu mới', confirm: 'Nhập lại mật khẩu mới',
      forgot: 'Quên mật khẩu?', update: 'Cập nhật mật khẩu', updating: 'Đang cập nhật…',
      show: 'Hiện mật khẩu', hide: 'Ẩn mật khẩu', requirementTitle: 'Mật khẩu cần có',
      length: 'Ít nhất 8 ký tự', letter: 'Ít nhất một chữ cái', digit: 'Ít nhất một chữ số',
      special: 'Ít nhất một ký tự đặc biệt', match: 'Mật khẩu nhập lại khớp', mismatch: 'Mật khẩu nhập lại không khớp.',
      changed: 'Đã đổi mật khẩu. Hãy đăng nhập lại để tiếp tục.',
      changeError: 'Không thể đổi mật khẩu. Hãy kiểm tra mật khẩu hiện tại rồi thử lại.',
      discard: 'Bạn đã nhập mật khẩu. Bỏ thay đổi này?',
    },
    mfa: {
      manageTitle: 'Quản lý xác thực hai bước', regenerate: 'Tạo mã khôi phục mới',
      regenerateDescription: 'Mã cũ sẽ không còn hiệu lực sau khi tạo mã mới.',
      regenerateConfirm: 'Tạo mã mới', regenerateWarning: 'Các mã khôi phục hiện tại sẽ bị vô hiệu.',
      disableTitle: 'Tắt xác thực hai bước?', disableWarning: 'Tài khoản sẽ mất lớp bảo vệ bổ sung. Mã khôi phục hiện tại cũng sẽ không còn dùng được.',
      disableAction: 'Tắt xác thực hai bước', disableConfirm: 'Xác nhận tắt',
      codesTitle: 'Lưu mã khôi phục', codesWarning: 'Mã chỉ hiển thị lần này. Hãy lưu chúng ở nơi an toàn.',
      savedCheck: 'Tôi đã lưu mã này', finish: 'Hoàn tất', copyCodes: 'Sao chép mã',
      copiedCodes: 'Đã sao chép mã khôi phục.', downloadCodes: 'Tải mã khôi phục',
      copyError: 'Không thể sao chép tự động. Hãy chọn và sao chép mã thủ công.',
      stepUp: 'Thao tác này cần phiên xác thực mạnh. Hãy đăng nhập lại bằng mã xác thực để tiếp tục.',
      reauthenticate: 'Đăng nhập lại bằng mã xác thực', enabledToast: 'Đã bật xác thực hai bước. Đăng xuất rồi đăng nhập lại bằng mã xác thực để cập nhật phiên.',
      disabledToast: 'Đã tắt xác thực hai bước.', regenerateToast: 'Đã tạo mã khôi phục mới.',
      verifyCode: 'Mã xác thực không đúng. Vui lòng thử lại.',
      closeBlocked: 'Hãy xác nhận đã lưu mã khôi phục trước khi đóng.',
    },
    setup: {
      eyebrow: 'THIẾT LẬP BẢO MẬT', title: 'Bật xác thực hai bước',
      step1: 'Cài ứng dụng', step2: 'Quét mã QR', step3: 'Lưu mã khôi phục',
      installTitle: 'Cài ứng dụng xác thực', installDescription: 'Cài một ứng dụng xác thực trên điện thoại, ví dụ Google Authenticator, Microsoft Authenticator hoặc 1Password.',
      continue: 'Tiếp tục', scanTitle: 'Kết nối ứng dụng xác thực', scanDescription: 'Quét mã QR bằng ứng dụng. Bạn cũng có thể nhập khóa thiết lập thủ công.',
      manualKey: 'Khóa nhập thủ công', code: 'Mã xác thực 6 số', codeHint: 'Nhập mã đang hiển thị trong ứng dụng.',
      verify: 'Xác nhận mã', verifying: 'Đang xác nhận…', codesTitle: 'Lưu mã khôi phục',
      codesDescription: 'Mỗi mã chỉ dùng được một lần. Mã sẽ không hiển thị lại sau khi bạn rời trang.',
      finish: 'Hoàn tất', setupError: 'Không thể bắt đầu thiết lập. Vui lòng thử lại.',
      confirmError: 'Không thể xác nhận mã. Hãy kiểm tra mã rồi thử lại.',
      leaveWarning: 'Thiết lập chưa hoàn tất. Rời trang sẽ hủy bước đang làm. Bạn muốn rời trang?',
      backToSecurity: 'Quay lại bảo mật',
    },
    devices: {
      title: 'Thiết bị đăng nhập', description: 'Xem các thiết bị đang dùng tài khoản của bạn.',
      emptyTitle: 'Quản lý thiết bị sẽ sớm khả dụng',
      emptyDescription: 'Hiện chưa có API để liệt kê hoặc đăng xuất phiên đăng nhập. Chúng tôi sẽ hiển thị thông tin khi tính năng sẵn sàng.',
    },
    tickets: {
      eyebrow: 'VÍ VÉ', title: 'Vé của tôi', description: 'Xem vé đã cấp và mở mã QR khi đến sự kiện.',
      tabsLabel: 'Lọc vé', tabs: { all: 'Tất cả', upcoming: 'Sắp tới', past: 'Đã bắt đầu', cancelled: 'Đã thu hồi' },
      fromDate: 'Suất diễn từ ngày', toDate: 'Đến ngày', clearDates: 'Xóa ngày lọc',
      showSession: 'Suất diễn', unknownEvent: 'Chưa có tên sự kiện', dateUnavailable: 'Chưa có giờ bắt đầu', venueUnavailable: 'Chưa có địa điểm', seatUnavailable: 'Chưa có dữ liệu ghế',
      ticketCount: (count: number) => `${count} vé`, orderLabel: 'Đơn hàng', ticketNumber: (ordinal: number) => `Vé số ${ordinal}`,
      issued: 'Đã cấp', revoked: 'Đã thu hồi', revokedNote: 'Vé đã bị thu hồi nên không thể dùng để vào cổng.',
      details: 'Chi tiết', openQr: 'Hiện mã QR', backToTickets: 'Vé của tôi',
      detailEyebrow: 'CHI TIẾT VÉ', showDate: 'Thời gian bắt đầu', venue: 'Địa điểm', seat: 'Ghế', createdAt: 'Ngày cấp vé',
      ticketId: 'Mã vé', copyTicketId: 'Sao chép mã', copied: 'Đã sao chép',
      emptyTitle: 'Bạn chưa có vé nào', emptyHint: 'Vé sẽ xuất hiện ở đây sau khi đơn hàng được thanh toán và vé đã được cấp.',
      emptyTab: { all: 'Không có vé nào.', upcoming: 'Không có vé sắp tới.', past: 'Chưa có suất nào đến giờ bắt đầu.', cancelled: 'Không có vé đã thu hồi.' },
      explore: 'Khám phá sự kiện', refresh: 'Kiểm tra lại', issuanceTitle: 'Đang cấp vé',
      issuanceHint: 'Đơn đã thanh toán. Ví sẽ tự làm mới khi vé được cấp.', issuanceOverdue: 'Vé chưa được cấp sau 10 phút. Vui lòng liên hệ bộ phận hỗ trợ về đơn hàng này.',
      loadedNote: (count: number) => `Đang hiển thị ${count} vé đã tải. Có thể còn vé ở trang sau.`,
      listError: 'Không tải được danh sách vé. Vui lòng thử lại.', loadMoreError: 'Không tải thêm được vé. Vui lòng thử lại.', loadMore: 'Tải thêm vé', loadingMore: 'Đang tải vé…',
      notFoundTitle: 'Không tìm thấy vé', notFoundHint: 'Vé này không có trong danh sách tài khoản của bạn.',
      qrEyebrow: 'VÉ ĐIỆN TỬ', qrEyebrowTitle: 'Vé điện tử', hideQr: 'Ẩn mã QR', qrFullscreen: 'Phóng to toàn màn hình', passPreview: 'Mã QR được tạo khi bạn mở', passNote: 'Mỗi mã chỉ dùng được một lần ở cổng soát vé. Không chia sẻ ảnh chụp mã cho người khác.', qrTitle: 'Mã QR vào cổng', qrLoading: 'Đang tạo mã QR…', qrInstruction: 'Tăng độ sáng màn hình và đưa mã cho nhân viên soát vé. Mã sẽ ẩn khi bạn rời màn hình.',
      qrAlt: (event: string, seat: string) => `Mã QR vào cổng · ${event} · ${seat}`,
      qrHidden: 'Mã QR đã được ẩn khi bạn rời màn hình. Tải mã mới trước khi vào cổng.', qrRetry: 'Tải mã QR mới',
      qrReveal: 'Chạm để hiện mã QR', qrHideShort: 'Ẩn mã', qrFullscreenShort: 'Phóng to', qrHiddenNote: 'Mã QR được ẩn để tránh bị chụp lén. Mã tự ẩn khi bạn rời màn hình.', statusLabel: 'Trạng thái',
      qrRevoked: 'Vé đã bị thu hồi nên không có mã QR.', qrShowCancelled: 'Suất diễn đã bị hủy. Vui lòng liên hệ bộ phận hỗ trợ về đơn hàng.',
      qrShowUnavailable: 'Suất diễn hiện không khả dụng. Vui lòng liên hệ quầy vé.', qrUnavailable: 'Dịch vụ mã QR chưa sẵn sàng. Vui lòng thử lại sau.',
      qrError: 'Không lấy được mã QR. Vui lòng thử lại.', sessionExpired: 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.',
    },
  },
  en: {
    common: {
      account: 'Account settings', profile: 'Profile', security: 'Security', devices: 'Login devices',
      tickets: 'My tickets', comingSoon: 'Coming soon', purchases: 'Purchases', pending: 'Pending orders', accountGroup: 'Account',
      signOut: 'Sign out', cancel: 'Cancel', close: 'Close', back: 'Back',
      save: 'Save changes', saving: 'Saving…', loading: 'Loading…', retry: 'Try again',
      copy: 'Copy', copied: 'Copied', download: 'Download .txt', confirm: 'Confirm',
      unsaved: 'You have unsaved changes. Leave this page?',
    },
    layout: {
      language: 'Language', vietnamese: 'Tiếng Việt', english: 'English',
      devicesDisabled: 'Device management will be available soon.',
    },
    profile: {
      eyebrow: 'TICKETBOX ACCOUNT', title: 'Your profile',
      description: 'Manage the information shown on your account.',
      accountType: 'User account', fallbackName: 'Ticketbox member', changeAvatar: 'Change photo', avatarSoon: 'Profile photo uploads will be available soon.',
      detailsTitle: 'Personal information', name: 'Display name', nameHint: 'This name appears on your profile.',
      email: 'Sign-in email', emailHint: 'Your email cannot be changed here.', emailUnavailable: 'No email available', emailLoadError: 'Could not load',
      nameRequired: 'Display name must be at least 2 characters.', nameTooLong: 'Display name can be up to 50 characters.',
      saveSuccess: 'Profile updated.', saveError: 'Could not update your profile. Please try again.',
      loadError: 'Could not load your account profile.', conflict: 'Your profile changed elsewhere. Reload the latest information.',
      discard: 'Discard changes',
    },
    security: {
      eyebrow: 'ACCOUNT PROTECTION', title: 'Security', description: 'Manage your password and two-factor authentication.',
      password: 'Password', passwordDescription: 'Change your password to protect your account.',
      lastChanged: 'Last changed', unknownDate: 'No information available', changePassword: 'Change password',
      twoFactor: 'Two-factor authentication', twoFactorDescription: 'Add protection with an authenticator app.',
      enabled: 'On', disabled: 'Off', manage: 'Manage', enable: 'Set up two-factor authentication',
      devicesDescription: 'Review and sign out of devices using your account.',
      signInGroup: 'Sign-in', signInGroupDescription: 'How you prove it is you each time you sign in.',
      dangerTitle: 'Danger zone', deleteAccount: 'Delete account', deleteUnavailable: 'This feature is not available yet.',
      statusLoading: 'Loading status…', statusError: 'Could not load two-factor status.',
      rateLimit: 'Too many requests. Please wait and try again.',
    },
    password: {
      title: 'Change password', description: 'Use a unique, hard-to-guess password to protect your account.',
      current: 'Current password', next: 'New password', confirm: 'Confirm new password',
      forgot: 'Forgot password?', update: 'Update password', updating: 'Updating…',
      show: 'Show password', hide: 'Hide password', requirementTitle: 'Your password must have',
      length: 'At least 8 characters', letter: 'At least one letter', digit: 'At least one number',
      special: 'At least one special character', match: 'Passwords match', mismatch: 'Passwords do not match.',
      changed: 'Password changed. Sign in again to continue.',
      changeError: 'Could not change your password. Check your current password and try again.',
      discard: 'You entered a password. Discard these changes?',
    },
    mfa: {
      manageTitle: 'Manage two-factor authentication', regenerate: 'Generate new recovery codes',
      regenerateDescription: 'Your current codes will stop working after new codes are generated.',
      regenerateConfirm: 'Generate codes', regenerateWarning: 'Your current recovery codes will be invalidated.',
      disableTitle: 'Turn off two-factor authentication?', disableWarning: 'Your account will lose this extra layer of protection. Current recovery codes will also stop working.',
      disableAction: 'Turn off two-factor authentication', disableConfirm: 'Confirm turn off',
      codesTitle: 'Save recovery codes', codesWarning: 'These codes are shown once. Store them somewhere safe.',
      savedCheck: 'I saved these codes', finish: 'Done', copyCodes: 'Copy codes',
      copiedCodes: 'Recovery codes copied.', downloadCodes: 'Download recovery codes',
      copyError: 'Could not copy automatically. Select and copy the codes manually.',
      stepUp: 'This action needs a stronger session. Sign in again with your authenticator code to continue.',
      reauthenticate: 'Sign in again with authenticator', enabledToast: 'Two-factor authentication enabled. Sign out and sign in again with your authenticator to update this session.',
      disabledToast: 'Two-factor authentication turned off.', regenerateToast: 'New recovery codes generated.',
      verifyCode: 'That code is incorrect. Please try again.',
      closeBlocked: 'Confirm that you saved the recovery codes before closing.',
    },
    setup: {
      eyebrow: 'SECURITY SETUP', title: 'Set up two-factor authentication',
      step1: 'Install app', step2: 'Scan QR code', step3: 'Save recovery codes',
      installTitle: 'Install an authenticator app', installDescription: 'Install an authenticator app on your phone, such as Google Authenticator, Microsoft Authenticator, or 1Password.',
      continue: 'Continue', scanTitle: 'Connect your authenticator app', scanDescription: 'Scan the QR code with your app, or enter the setup key manually.',
      manualKey: 'Setup key', code: '6-digit verification code', codeHint: 'Enter the code currently shown in your app.',
      verify: 'Verify code', verifying: 'Verifying…', codesTitle: 'Save your recovery codes',
      codesDescription: 'Each code can be used once. They will not be shown again after you leave this page.',
      finish: 'Finish', setupError: 'Could not start setup. Please try again.',
      confirmError: 'Could not verify the code. Check it and try again.',
      leaveWarning: 'Setup is not complete. Leaving will discard your current step. Do you want to leave?',
      backToSecurity: 'Back to security',
    },
    devices: {
      title: 'Login devices', description: 'Review the devices using your account.',
      emptyTitle: 'Device management is coming soon',
      emptyDescription: 'There is no API yet to list or sign out login sessions. Device details will appear when this feature is ready.',
    },
    tickets: {
      eyebrow: 'TICKET WALLET', title: 'My tickets', description: 'View issued tickets and open the QR code at the event.',
      tabsLabel: 'Filter tickets', tabs: { all: 'All', upcoming: 'Upcoming', past: 'Started', cancelled: 'Revoked' },
      fromDate: 'Show date from', toDate: 'Through date', clearDates: 'Clear dates',
      showSession: 'Show time', unknownEvent: 'Event name unavailable', dateUnavailable: 'Start time unavailable', venueUnavailable: 'Venue unavailable', seatUnavailable: 'Seat details unavailable',
      ticketCount: (count: number) => `${count} tickets`, orderLabel: 'Order', ticketNumber: (ordinal: number) => `Ticket ${ordinal}`,
      issued: 'Issued', revoked: 'Revoked', revokedNote: 'This ticket was revoked and cannot be used for entry.',
      details: 'Details', openQr: 'Open QR code', backToTickets: 'Back to my tickets',
      detailEyebrow: 'TICKET DETAILS', showDate: 'Start time', venue: 'Venue', seat: 'Seat', createdAt: 'Issued on',
      ticketId: 'Ticket ID', copyTicketId: 'Copy ID', copied: 'Copied',
      emptyTitle: 'No tickets yet', emptyHint: 'Tickets will appear here after an order is paid and the tickets have been issued.',
      emptyTab: { all: 'No tickets found.', upcoming: 'No upcoming tickets.', past: 'No shows have started yet.', cancelled: 'No revoked tickets.' },
      explore: 'Explore events', refresh: 'Check again', issuanceTitle: 'Issuing your tickets',
      issuanceHint: 'Your order is paid. This wallet will refresh when the tickets are issued.', issuanceOverdue: 'Tickets have not arrived after 10 minutes. Please contact support about this order.',
      loadedNote: (count: number) => `Showing ${count} loaded tickets. More may be available on the next page.`,
      listError: 'Could not load your tickets. Please try again.', loadMoreError: 'Could not load more tickets. Please try again.', loadMore: 'Load more tickets', loadingMore: 'Loading tickets…',
      notFoundTitle: 'Ticket not found', notFoundHint: 'This ticket is not in your account.',
      qrEyebrow: 'E-TICKET', qrEyebrowTitle: 'E-ticket', hideQr: 'Hide QR code', qrFullscreen: 'Show full screen', passPreview: 'The QR code is created when you open it', passNote: 'Each code works once at the gate. Do not share screenshots of it.', qrTitle: 'Entry QR code', qrLoading: 'Preparing QR code…', qrInstruction: 'Open this screen at the entrance for staff to scan. Do not share the QR image.',
      qrAlt: (event: string, seat: string) => `Entry QR code · ${event} · ${seat}`,
      qrHidden: 'The QR code was hidden when you left this screen. Load a fresh code before entry.', qrRetry: 'Load a new QR code',
      qrReveal: 'Tap to show QR code', qrHideShort: 'Hide code', qrFullscreenShort: 'Full screen', qrHiddenNote: 'The QR code stays hidden so nobody can photograph it. It hides again when you leave this screen.', statusLabel: 'Status',
      qrRevoked: 'This ticket was revoked, so it has no QR code.', qrShowCancelled: 'The show was cancelled. Contact support about your order.',
      qrShowUnavailable: 'This show is currently unavailable. Please contact the ticket desk.', qrUnavailable: 'QR service is not ready yet. Please try again later.',
      qrError: 'Could not load the QR code. Please try again.', sessionExpired: 'Your session expired. Please sign in again.',
    },
  },
} as const;

export type AccountLocale = keyof typeof accountMessages;
export type AccountMessages = typeof accountMessages.vi | typeof accountMessages.en;

interface AccountLanguageValue {
  locale: AccountLocale;
  setLocale: (locale: AccountLocale) => void;
  messages: AccountMessages;
}

const AccountLanguageContext = createContext<AccountLanguageValue | null>(null);
const LANGUAGE_KEY = 'ticketbox.account.locale';

function initialLocale(): AccountLocale {
  try {
    const saved = window.localStorage.getItem(LANGUAGE_KEY);
    if (saved === 'vi' || saved === 'en') return saved;
  } catch {
    // Storage may be unavailable in a private browsing context.
  }
  return navigator.language.toLowerCase().startsWith('en') ? 'en' : 'vi';
}

export function AccountLanguageProvider({
  children,
  fixedLocale,
}: {
  children: ReactNode;
  fixedLocale?: AccountLocale;
}) {
  const [locale, setLocale] = useState<AccountLocale>(initialLocale);
  useEffect(() => {
    if (fixedLocale) return;
    try {
      window.localStorage.setItem(LANGUAGE_KEY, locale);
    } catch {
      // The selection still applies for this page session.
    }
  }, [locale, fixedLocale]);

  const activeLocale = fixedLocale ?? locale;

  return (
    <AccountLanguageContext.Provider
      value={{ locale: activeLocale, setLocale, messages: accountMessages[activeLocale] }}
    >
      {children}
    </AccountLanguageContext.Provider>
  );
}

export function useAccountLanguage(): AccountLanguageValue {
  const value = useContext(AccountLanguageContext);
  if (!value) throw new Error('useAccountLanguage must be used inside AccountLanguageProvider');
  return value;
}

/** Organizer routes also render this shell in isolated tests and embedded contexts. */
