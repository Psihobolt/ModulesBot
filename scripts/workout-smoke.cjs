#!/usr/bin/env node
// Запуск из корня MultiBot: node scripts/workout-smoke.cjs
// Либо передайте первым аргументом путь к доверенному prototype.html.
// Исполняет локальный JS макета. Ограниченная модель DOM, без браузера и сервера.
'use strict';
const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const html = fs.readFileSync(process.argv[2] || 'docs/product/prototype.html', 'utf8');
const scripts = [...html.matchAll(/<script>([\s\S]*?)<\/script>/gi)];
assert.equal(scripts.length, 1, 'Ожидался один встроенный скрипт прототипа');

function open(hash = '#workout', confirm = () => true, now = Date.now()) {
  const elements = {};
  const element = id => (elements[id] ??= {});
  const app = {
    classList: { toggle() {} }, style: { setProperty() {} }, addEventListener() {},
    querySelector(selector) { return selector === '[data-act="createExercise"]' ? element('createExercise') : null; }
  };
  const fields = {};
  const discardDialog = { open: false, showModal() { this.open = true; }, close() { this.open = false; } };
  const view = { scrollY: 0, scrollTo(x, y) { this.scrollY = y; } };
  const messages = [];
  const document = {
    querySelector(selector) { assert.equal(selector, '#app'); return app; },
    getElementById(id) {
      if (id.startsWith('recordExercise')) {
        assert.ok(app.innerHTML.includes('id="' + id + '"'));
        return { focus() { view.focused = id; }, scrollIntoView() { view.scrolled = id; } };
      }
      if (id === 'historyEntries' || id === 'reviewDuration' || id === 'reviewError' || id === 'exerciseNameStatus' || id === 'catalogResults') return element(id);
      if (id === 'discardSetDialog') return discardDialog;
      if (id === 'setSaveError' || id === 'setSave') return element(id);
      const tag = [...app.innerHTML.matchAll(/<input [^>]+>/g)]
        .find(([tag]) => tag.includes('id="' + id + '"'));
      assert.ok(tag, 'Нет поля ' + id);
      return { value: fields[id] ?? tag[0].match(/value="([^"]*)"/)[1] };
    }
  };
  class DemoDate extends Date {
    static now() { return now; }
  }
  const ctx = vm.createContext({ document, Date: DemoDate, location: { hash }, window: view,
    alert: msg => messages.push(msg), confirm, setInterval() {} });
  vm.runInContext(scripts[0][1], ctx, { filename: 'prototype.html', timeout: 2000 });
  function click(act, inputs = {}) {
    assert.ok(app.innerHTML.includes('data-act="' + act + '"'), 'Нет кнопки ' + act + ' на экране ' + hash);
    Object.assign(fields, inputs);
    try {
      app.onclick({ target: { closest: () => ({ dataset: { act }, isConnected: true }) } });
    } finally { for (const id of Object.keys(fields)) delete fields[id]; }
  }
  return {
    click, messages, page: () => app.innerHTML, element, view, discardDialog,
    change(id, value) { app.onchange({ target: { id, value } }); },
    input(id, value) { app.oninput({ target: { id, value } }); },
    count: pattern => (app.innerHTML.match(pattern) || []).length,
    see: pattern => assert.match(app.innerHTML, pattern),
    go: (...actions) => actions.forEach(act => click(act))
  };
}

const scenarios = {
  'Свободная тренировка, ввод с запятой и исправление без дубля'() {
    const ui = open();
    ui.go('begin');
    ui.see(/Выберите первое упражнение/);
    ui.go('catalog', 'add0', 'pick0');
    ui.see(/В прошлый раз/);
    ui.click('save', { kg: '40,25', reps: '10' });
    ui.see(/40,25 кг × 10/);
    ui.go('edit0', 'step0.1', 'kg+', 'save', 'list', 'check');
    ui.see(/40,35 кг × 10/);
    assert.equal(ui.count(/<li>/g), 1);
  },
  'Отказ при дробном числе повторений'() {
    const ui = open();
    ui.go('begin', 'catalog', 'add0', 'pick0');
    ui.click('save', { kg: '25', reps: '2,5' });
    assert.equal(ui.messages.length, 1);
    ui.go('list', 'check');
    ui.see(/Подходы · 0/);
  },
  'Правка с экрана проверки, короткий итог и полная запись'() {
    const ui = open('#workout-review');
    ui.see(/Незавершённые упражнения/);
    ui.see(/Тяга блока<small>Осталось 3 подхода/);
    ui.see(/Разгибание ног<small>Осталось 1 подход/);
    ui.go('reviewSet0');
    ui.see(/Правка подхода № 1/);
    ui.click('save', { kg: '65', reps: '10' });
    ui.see(/65 кг × 10/);
    assert.equal(ui.count(/<li>/g), 5);
    ui.click('finish', {reviewEnd: '2000-01-01T10:00'});
    ui.see(/Проверка тренировки/);
    ui.click('finish');
    ui.see(/Тренировка завершена/);
    ui.see(/Подходы · 5/);
    assert.equal(ui.count(/<li>/g), 0);
    ui.go('record0');
    ui.see(/65 кг × 10/);
    assert.equal(ui.count(/<li>/g), 5);
  },
  'Запись показывает время начала и выбранное окончание после полуночи'() {
    const start = new Date(2026, 11, 22, 23, 50).getTime();
    const ui = open('#workout', undefined, start);
    ui.go('begin', 'check');
    ui.click('finish', { reviewEnd: '2026-12-23T00:25' });
    ui.see(/Время занятия · <span id="reviewDuration">35:00/);
    ui.go('record0');
    ui.see(/Начало<\/dt><dd><time datetime="2026-12-22T23:50">23:50/);
    ui.see(/Окончание<\/dt><dd><time datetime="2026-12-23T00:25">00:25<\/time><small>23\.12\.2026/);
    ui.go('gym', 'history', 'record0');
    ui.see(/23:50<\/time>.*00:25<\/time><small>23\.12\.2026/);
  },
  'Создание личного упражнения и выбор существующего при совпадении'() {
    const ui = open();
    ui.go('begin', 'catalog');
    ui.input('exerciseSearch', '  ТЯГА БЛОКА  ');
    assert.match(ui.element('catalogResults').innerHTML, /Тяга блока.*Создать «ТЯГА БЛОКА»/);
    ui.go('newExercise');
    ui.see(/Такое упражнение уже есть/);
    ui.see(/data-act="createExercise" disabled/);
    ui.click('choose1', { exerciseName: '  ТЯГА БЛОКА  ' });
    ui.see(/<h1>Тяга блока<\/h1>/);
    ui.go('list', 'catalog', 'newExercise');
    ui.input('exerciseName', 'Тяга гантели <узкий хват>');
    assert.equal(ui.element('createExercise').disabled, false);
    ui.click('createExercise', { exerciseName: 'Тяга гантели <узкий хват>' });
    ui.see(/Тяга гантели &lt;узкий хват&gt;/);
    ui.see(/Новый подход № 1/);
    ui.go('list', 'catalog', 'newExercise');
    ui.click('createExercise', { exerciseName: 'Тяга гантели <узкий хват>' });
    ui.see(/Новое упражнение/);
  },
  'Доступ к отложенному упражнению и рост прогресса'() {
    const ui = open('#active-workout');
    ui.see(/5 из 12/);
    ui.go('pick1');
    ui.see(/Вернуть в работу/);
    ui.click('save', { kg: '30', reps: '8' });
    ui.go('list');
    ui.see(/6 из 12/);
    ui.go('pick1');
    ui.see(/Отложить упражнение/);
  },
  'История по месяцам и возврат из записи к фильтру'() {
    const ui = open();
    ui.go('history');
    ui.see(/Декабрь 2026.*Жим штанги лёжа · Тяга блока.*Ноябрь 2026/);
    ui.change('historyExercise', '1');
    const filtered = ui.element('historyEntries').innerHTML;
    assert.equal((filtered.match(/data-act="record[0-9]+"/g) || []).length, 2);
    assert.doesNotMatch(filtered, /Ноябрь/);
    ui.view.scrollY = 120;
    ui.go('record0');
    assert.equal(ui.view.focused, 'recordExercise1');
    assert.equal(ui.view.scrolled, 'recordExercise1');
    ui.see(/Тяга блока<\/h2><ol><li>35 кг × 12/);
    ui.go('history');
    ui.see(/<option value="1" selected>Тяга блока/);
    assert.equal(ui.view.scrollY, 120);
    assert.doesNotMatch(ui.page(), /Ноябрь/);
  },
  'Два варианта выхода после изменения подхода'() {
    const ui = open();
    ui.go('begin', 'catalog', 'add0', 'pick0');
    ui.click('list');
    ui.see(/Выберите первое упражнение|Завершить тренировку/);
    assert.equal(ui.discardDialog.open, false);
    ui.go('pick0');
    ui.click('list', { kg: '45' });
    assert.equal(ui.discardDialog.open, true);
    ui.go('keepSetInput');
    ui.see(/Новый подход № 1/);
    ui.click('list', { kg: '45' });
    ui.go('discardSetInput', 'check');
    ui.see(/Подходы · 0/);
  },
  'Повтор сохранения после сбоя записывает ровно один подход'() {
    const ui = open('#workout-save-error');
    ui.click('save', { kg: '42,5', reps: '9' });
    assert.equal(ui.element('setSave').textContent, 'Повторить');
    assert.equal(ui.element('setSaveError').hidden, false);
    assert.doesNotMatch(ui.page(), /42,5 кг × 9/);
    ui.click('save', { kg: '42,5', reps: '9' });
    ui.go('list', 'check');
    ui.see(/42,5 кг × 9/);
    ui.see(/Подходы · 1/);
  },
  'Конфликт показывает оба варианта, принятие сохраняет актуальный подход'() {
    const ui = open('#workout-set-conflict');
    ui.go('save');
    ui.see(/Сейчас в дневнике<\/dt><dd>60 кг × 12/);
    ui.see(/Твой ввод<\/dt><dd>65 кг × 10/);
    ui.go('acceptSetVersion', 'list', 'check');
    ui.see(/60 кг × 12/);
    assert.doesNotMatch(ui.page(), /65 кг × 10/);
    ui.see(/Подходы · 1/);
  },
  'Возврат из конфликта сохраняет ввод до повторного подтверждения'() {
    const ui = open('#workout-set-conflict');
    ui.go('save', 'reviewSetInput');
    ui.see(/id="kg"[^>]+value="65"/);
    ui.see(/id="reps"[^>]+value="10"/);
    ui.see(/data-act="edit0">60 кг × 12/);
    ui.go('save', 'list', 'check');
    ui.see(/65 кг × 10/);
    ui.see(/Подходы · 1/);
  },
  'Удаление на проверке пустой тренировки требует подтверждения'() {
    let confirmed = false;
    const ui = open('#workout', () => confirmed);
    ui.go('begin', 'check', 'deleteWorkout');
    ui.see(/Проверка тренировки/);
    confirmed = true;
    ui.go('deleteWorkout', 'history');
    assert.equal(ui.count(/data-act="record[0-9]+"/g), 3);
  },
  'Пустое занятие сохраняется как посещение после подтверждения'() {
    const ui = open();
    ui.go('begin', 'check');
    ui.see(/Сохранить как посещение/);
    ui.go('list', 'check', 'finish', 'gym');
    ui.see(/Посещение без подходов/);
    assert.equal(ui.count(/data-act="record\d+"/g), 3);
    ui.go('history', 'record0');
    ui.see(/Подходы · 0/);
  }
};
let passed = 0;
for (const [name, run] of Object.entries(scenarios)) {
  try { run(); passed++; console.log('OK', name); }
  catch (error) {
    console.error('FAIL', name, '\n', String(error.message).slice(0, 250));
    process.exitCode = 1;
  }
}
console.log('Пройдено ' + passed + ' из ' + Object.keys(scenarios).length);
