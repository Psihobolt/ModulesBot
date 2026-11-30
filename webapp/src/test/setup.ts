import '@testing-library/jest-dom/vitest';

// Часовой пояс тестов фиксирован и не UTC (UTC+10, без перехода на летнее время): проверки «HH:MM» не должны
// проходить на реализации через getUTC*. Присваивание до первого использования Date в воркере.
process.env.TZ = 'Asia/Vladivostok';
