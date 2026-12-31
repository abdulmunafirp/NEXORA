import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { PageHeader } from '@/shared/components/PageHeader';
import { STOCK_DOCUMENT_CONFIGS } from '../components/stock/documentTypes';
import { StockDocumentsWorkspace } from '../components/stock/StockDocumentsWorkspace';

const config = STOCK_DOCUMENT_CONFIGS.Melt;

/** Inventory → Melting (StockManagement.md §1.10). */
export default function MeltingPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title={config.title} titleExtra={<ScreenHelpButton />} subtitle={config.subtitle} />
      <StockDocumentsWorkspace config={config} />
    </div>
  );
}
