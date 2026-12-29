import { createMemoryHistory } from 'history';
import React from 'react';
import ReactDOM from 'react-dom';
import { Provider } from 'react-redux';
import { Router } from 'react-router-dom';
import PlexUsers from 'Settings/Users/PlexUsers';
import { set } from 'Store/Actions/baseActions';
import createAppStore from 'Store/createAppStore';
import themes from 'Styles/Themes';
import { fetchTranslations } from 'Utilities/String/translate';

import 'Styles/globals.css';
import '../src/index.css';

const history = createMemoryHistory();
const store = createAppStore(history);
store.dispatch(set({ section: 'settings.ui', item: { shortDateFormat: 'MMM D YYYY', longDateFormat: 'dddd, MMMM D YYYY', timeFormat: 'HH:mm', showRelativeDates: false } }));
Object.entries(themes.dark).forEach(([key, value]) => {
  document.documentElement.style.setProperty(`--${key}`, value);
});

fetchTranslations().then(() => {
  ReactDOM.render(<Provider store={store}><Router history={history}><PlexUsers /></Router></Provider>, document.getElementById('root'));
});
