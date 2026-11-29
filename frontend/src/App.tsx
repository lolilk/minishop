import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ProductList } from './features/catalog/ProductList';

const queryClient = new QueryClient();

export default function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <ProductList />
    </QueryClientProvider>
  );
}
