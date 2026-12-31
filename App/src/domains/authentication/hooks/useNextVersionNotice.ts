import { App } from 'antd';

/** One key for all features, so repeated clicks replace the notice instead of stacking up. */
const NOTICE_KEY = 'next-version';

/** Tells the user that a feature shown on the page is not available yet. */
export function useNextVersionNotice(): (feature: string) => void {
  const { notification } = App.useApp();
  return (feature) => notification.info({
    key: NOTICE_KEY, title: feature, description: 'This feature will be released in the next version.', placement: 'topRight', duration: 4,
  });
}
