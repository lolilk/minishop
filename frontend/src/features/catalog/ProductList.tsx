import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { fetchProducts, formatVnd } from './api';

export function ProductList() {
  const [search, setSearch] = useState('');
  const { data, isPending, isError, error } = useQuery({
    queryKey: ['products', search],
    queryFn: () => fetchProducts(search),
  });

  return (
    <main style={{ maxWidth: 640, margin: '2rem auto', fontFamily: 'system-ui' }}>
      <h1>MiniShop</h1>
      <label htmlFor="search">Tìm sản phẩm </label>
      <input
        id="search"
        value={search}
        onChange={(e) => {
          setSearch(e.target.value);
        }}
      />
      {isPending && <p>Đang tải…</p>}
      {isError && <p role="alert">Lỗi: {error.message}</p>}
      {data?.items.length === 0 && <p>Không có sản phẩm phù hợp.</p>}
      <ul>
        {data?.items.map((p) => (
          <li key={p.id}>
            {p.name} — <strong>{formatVnd(p.price)}</strong>
          </li>
        ))}
      </ul>
      {data && <p>Tổng: {data.total} sản phẩm</p>}
    </main>
  );
}
