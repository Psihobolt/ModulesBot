import type { WebModule } from '../platform/router';
import { movieNightModule } from './movie-night';
import { workoutModule } from './workout';

export const modules: WebModule[] = [movieNightModule, workoutModule];
