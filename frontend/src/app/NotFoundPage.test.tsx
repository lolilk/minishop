import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { catalogApi } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

describe('Trang 404', () => {
  it('hiển thị trang 404 khi vào đường dẫn không tồn tại', async () => {
    renderRoutes(routes, '/duong-dan-khong-ton-tai');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Không tìm thấy trang' }),
    ).toBeInTheDocument();
  });

  it('bấm "Về trang chủ" thì quay về trang chủ', async () => {
    server.use(...catalogApi().handlers); // trang chủ là danh sách sản phẩm
    const user = userEvent.setup();
    const { router } = renderRoutes(routes, '/khong-co');

    await user.click(await screen.findByRole('link', { name: 'Về trang chủ' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Sản phẩm' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/');
  });
});
