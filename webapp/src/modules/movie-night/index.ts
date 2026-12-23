import type { WebModule } from '../../platform/router';
import './movie-night.css';
import { movieNightApi } from './api';
import { resolveStartParam, routes } from './routes';

export const movieNightModule: WebModule = {
  name: 'movienight',
  title: 'Киновечер',
  basePath: '/movienight',
  routes,
  resolveStartParam,
  card: {
    artwork: 'cinema',
    description: 'Группы и личная коллекция фильмов',
    loadStatus: async () => {
      const [groups, titles] = await Promise.all([movieNightApi.listGroups(), movieNightApi.listCollection()]);
      return `Группы · ${groups.length}  Коллекция · ${titles.length}`;
    },
  },
};
