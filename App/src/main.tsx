import '@fontsource-variable/inter';
import '@fontsource-variable/quicksand';
import '@fontsource/julius-sans-one';
import './styles/index.css';
import './styles/modern.css';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './app/App';

const rootElement = document.getElementById('root');
if (!rootElement) {
  throw new Error('Root element "#root" was not found.');
}

createRoot(rootElement).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
