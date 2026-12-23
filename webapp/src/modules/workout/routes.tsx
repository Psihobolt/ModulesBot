import type { RouteObject } from 'react-router';
import { ExerciseCatalog } from './Catalog';
import { ExerciseScreen } from './ExerciseScreen';
import { ReviewWorkout, WorkoutResult } from './Finish';
import { HistoryScreen, WorkoutRecord } from './History';
import { ActiveWorkout, WorkoutHome } from './Overview';
import { WorkoutLayout } from './WorkoutLayout';

export const routes: RouteObject[] = [
  {
    element: <WorkoutLayout />,
    children: [
      { index: true, element: <WorkoutHome /> },
      { path: 'active', element: <ActiveWorkout /> },
      { path: 'active/catalog', element: <ExerciseCatalog /> },
      { path: 'active/:exerciseId', element: <ExerciseScreen /> },
      { path: 'finish', element: <ReviewWorkout /> },
      { path: 'finish/result', element: <WorkoutResult /> },
      { path: 'history', element: <HistoryScreen /> },
      { path: 'history/:sessionId', element: <WorkoutRecord /> },
    ],
  },
];
