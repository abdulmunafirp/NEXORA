import { App } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { Voucher } from '../models/voucherModels';
import { voucherService } from '../services/voucherService';
import { printVoucher } from '../components/vouchers/voucherPrint';
import type { VoucherEditor } from './useVoucherEditor';

type Run = ReturnType<typeof useAction>['run'];

/** Post and reverse answer with the posting result, so the voucher is read again afterwards. */
function usePostingActions(voucher: Voucher | null, adopt: (next: Voucher) => Voucher, run: Run) {
  const refresh = async (id: string) => adopt(await voucherService.get(id));
  const post = () => void run(async () => {
    if (!voucher) return undefined;
    const result = await voucherService.post(voucher);
    await refresh(voucher.journal.id);
    return result;
  }, { success: 'Voucher posted.' });
  const reverse = () => void run(async () => {
    if (!voucher) return undefined;
    const result = await voucherService.reverse(voucher, null, null);
    await refresh(voucher.journal.id);
    return result;
  }, { success: 'Voucher reversed; the reversal journal is posted.' });
  const print = () => void run(async () => (voucher ? printVoucher(await voucherService.printData(voucher.journal.id)) : undefined));
  return { post, reverse, print };
}

/**
 * Save, submit (saving first), withdraw, cancel, copy, post, reverse and print of the voucher in the drawer. Each result
 * replaces the drawer's voucher; the list reloads. Server warnings are shown after a submit.
 */
export function useVoucherActions(editor: VoucherEditor, initial: Voucher | null, onChanged: () => void, onOpen: (id: string) => void) {
  const { message } = App.useApp();
  const { run, busy } = useAction();
  const [voucher, setVoucher] = useState<Voucher | null>(initial);
  const [cancelling, setCancelling] = useState(false);
  const adopt = (next: Voucher) => { setVoucher(next); editor.reset(next); onChanged(); return next; };
  const persist = async () => adopt(await (voucher ? voucherService.update(voucher.journal.id, editor.toRequest(), voucher.journal.rowVersion) : voucherService.create(editor.toRequest())));
  const save = () => void run(persist, { success: 'Draft saved.' });
  const submit = () => void run(async () => {
    const saved = editor.dirty || !voucher ? await persist() : voucher;
    const result = await voucherService.submit(saved);
    adopt(await voucherService.get(saved.journal.id));
    result.warnings.forEach((w) => void message.warning(`${w.message} (line ${w.lineNumbers.join(', ')})`, 8));
    return result;
  }, { success: 'Voucher submitted for approval.' });
  const withdraw = () => void run(async () => (voucher ? adopt(await voucherService.withdraw(voucher)) : undefined), { success: 'Voucher withdrawn; it is a draft again.' });
  const cancel = (reason: string | null) => void run(async () => {
    if (!voucher) return undefined;
    setCancelling(false);
    return adopt(await voucherService.cancel(voucher, reason));
  }, { success: 'Voucher cancelled.' });
  const copy = () => void run(async () => {
    if (!voucher) return undefined;
    const created = await voucherService.copy(voucher.journal.id);
    onChanged();
    onOpen(created.journal.id);
    return created;
  }, { success: 'Copy created as a new draft.' });
  return { voucher, busy, save, submit, withdraw, cancel, copy, cancelling, setCancelling, ...usePostingActions(voucher, adopt, run) };
}
