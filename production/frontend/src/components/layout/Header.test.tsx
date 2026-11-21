import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import Header from './Header';

const { getCategories } = vi.hoisted(() => ({ getCategories: vi.fn() }));
vi.mock('../../shared/catalogApi', () => ({ catalogApi: { getCategories } }));
vi.mock('../../shared/auth', () => ({
  useAuth: () => ({ isAuthenticated: false, logout: vi.fn(), session: null }),
}));

/** Danh sách BE trả về — cố tình khác mockData cũ (có mục "Lễ hội & Hội chợ"). */
const API_CATEGORIES = [
  { slug: 'live-music', name: 'Nhạc sống' },
  { slug: 'stage-art', name: 'Sân khấu & Nghệ thuật' },
  { slug: 'sport', name: 'Thể thao' },
  { slug: 'festival-market', name: 'Lễ hội & Hội chợ' },
  { slug: 'travel-experience', name: 'Tham quan & Trải nghiệm' },
];

function mount(url = '/') {
  return render(
    <MemoryRouter initialEntries={[url]}>
      <Header />
      <Routes>
        <Route path="/catalog" element={<p>catalog destination</p>} />
      </Routes>
    </MemoryRouter>
  );
}

describe('Header category navigation', () => {
  beforeEach(() => {
    getCategories.mockReset();
    getCategories.mockResolvedValue(API_CATEGORIES);
  });

  it('renders the active categories returned by the backend', async () => {
    mount();
    expect(getCategories).toHaveBeenCalled();
    for (const category of API_CATEGORIES) {
      expect(await screen.findByRole('link', { name: category.name })).toHaveAttribute(
        'href',
        `/catalog?category=${category.slug}`
      );
    }
    // Không còn mục hard-code trong mockData.
    expect(screen.queryByRole('link', { name: 'Khác' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Vé bán lại' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Blog' })).not.toBeInTheDocument();
  });

  it('exposes the category row as a keyboard-scrollable region', async () => {
    mount();
    await screen.findByRole('link', { name: 'Nhạc sống' });
    // Hàng cuộn ngang phải focus được để cuộn bằng phím, và có tên cho screen reader.
    expect(screen.getByRole('list', { name: 'Danh mục sự kiện' })).toHaveAttribute('tabindex', '0');
  });

  it('navigates to /catalog?category=<slug> instead of a #anchor', async () => {
    mount();
    const sport = await screen.findByRole('link', { name: 'Thể thao' });
    fireEvent.click(sport);
    expect(screen.getByText('catalog destination')).toBeInTheDocument();
    expect(sport).toHaveAttribute('href', '/catalog?category=sport');
  });

  it('navigates from the mobile drawer too', async () => {
    mount();
    fireEvent.click(screen.getByRole('button', { name: 'Menu' }));
    const links = await screen.findAllByRole('link', { name: 'Lễ hội & Hội chợ' });
    fireEvent.click(links[links.length - 1]);
    expect(screen.getByText('catalog destination')).toBeInTheDocument();
  });

  it('keeps the bundled list when the categories API fails', async () => {
    getCategories.mockRejectedValue(new Error('offline'));
    mount();
    await waitFor(() =>
      expect(screen.getByRole('link', { name: 'Nhạc sống' })).toBeInTheDocument()
    );
    expect(screen.getByRole('link', { name: 'Nhạc sống' })).toHaveAttribute(
      'href',
      '/catalog?category=live-music'
    );
  });
});
