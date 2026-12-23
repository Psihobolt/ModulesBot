import type { WebModule } from '../../platform/router';
import { workoutApi } from './api';
import { routes } from './routes';
import './workout.css';

export const workoutModule: WebModule = {
  name: 'workout',
  title: 'Дневник тренировок',
  basePath: '/workout',
  requiresAvailability: true,
  routes,
  card: {
    artwork: 'workout',
    description: 'Тренировки и история занятий',
    loadStatus: async () => {
      const state = await workoutApi.state();
      return state.active ? 'Тренировка идёт' : `Завершено занятий · ${state.completedCount}`;
    },
  },
};
