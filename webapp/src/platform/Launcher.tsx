import { useEffect, useState, type ReactElement } from 'react';
import { Link } from 'react-router';
import { invalidateAccess, useModuleAccess } from './moduleAccess';
import type { WebModule } from './router';

function artwork(kind: 'cinema' | 'workout'): ReactElement {
  return (
    <svg className="launcher__art" viewBox="0 0 160 150" aria-hidden="true">
      <ellipse cx="80" cy="128" rx="50" ry="5" fill="currentColor" opacity=".16" />
      {kind === 'cinema' ? (
        <g transform="rotate(-12 80 75)">
          <rect x="28" y="62" width="103" height="55" rx="8" fill="var(--cinema-art-frame)" />
          <path d="M37 78h85v31H37z" fill="var(--cinema-art-screen)" />
          <path d="m73 83 21 11-21 11Z" fill="var(--cinema-art-play)" />
          <rect x="28" y="42" width="103" height="17" rx="3" fill="var(--cinema-art-clapper)" />
          <path d="m42 43 14 15m10-15 14 15m10-15 14 15m10-15 14 15" stroke="var(--cinema-art-stripe)" strokeWidth="7" />
        </g>
      ) : (
        <g transform="rotate(-33 80 76)">
          <path d="M12 67h136v19H12z" fill="var(--workout-art-bar)" />
          <rect x="25" y="45" width="20" height="63" rx="9" fill="var(--workout-art-outer)" />
          <rect x="44" y="38" width="17" height="77" rx="8" fill="var(--workout-art-inner)" />
          <rect x="99" y="38" width="17" height="77" rx="8" fill="var(--workout-art-inner)" />
          <rect x="115" y="45" width="20" height="63" rx="9" fill="var(--workout-art-outer)" />
          <path d="M65 70h30v4H65z" fill="var(--workout-art-reflection)" />
        </g>
      )}
    </svg>
  );
}

function readHidden(): string[] {
  try {
    const value: unknown = JSON.parse(localStorage.getItem('multibot.hidden-card-status') ?? '[]');
    return Array.isArray(value) ? value.filter((name): name is string => typeof name === 'string') : [];
  } catch {
    return [];
  }
}

function Card({ module, showStatus }: { module: WebModule; showStatus: boolean }): ReactElement {
  const [status, setStatus] = useState('');
  const access = useModuleAccess();
  const loadStatus = module.card?.loadStatus;

  useEffect(() => {
    if (!showStatus || !loadStatus) return;
    let active = true;
    void loadStatus().then(
      (value) => { if (active) setStatus(value); },
      (error: unknown) => { if (active && module.requiresAvailability) invalidateAccess(access, error); },
    );
    return () => { active = false; };
  }, [access, loadStatus, module.requiresAvailability, showStatus]);

  return (
    <li>
      <Link to={module.basePath} className={`launcher__card launcher__card--${module.card?.artwork ?? 'standard'}`}>
        <span className="launcher__card-title">{module.title}</span>
        {module.card && <>
          <span className="launcher__description">{module.card.description}</span>
          {showStatus && status && <span className="launcher__status">{status}</span>}
          <span className="launcher__link">Открыть <span aria-hidden="true">→</span></span>
          {artwork(module.card.artwork)}
        </>}
      </Link>
    </li>
  );
}

export function Launcher({ firstName, modules }: { firstName: string; modules: WebModule[] }): ReactElement {
  const [hidden, setHidden] = useState(readHidden);
  const [settings, setSettings] = useState(false);

  function toggle(name: string) {
    const next = hidden.includes(name) ? hidden.filter((item) => item !== name) : [...hidden, name];
    setHidden(next);
    try {
      localStorage.setItem('multibot.hidden-card-status', JSON.stringify(next));
    } catch { /* Настройка продолжает действовать до закрытия приложения. */ }
  }

  return (
    <main className="screen launcher">
      <header className="launcher__header">
        <strong>MultiBot</strong>
        <button type="button" aria-expanded={settings} onClick={() => setSettings(!settings)}>Настроить</button>
      </header>
      <p className="screen__text">Привет, {firstName}!</p>
      <h1 className="screen__title">Мои приложения</h1>
      {settings && (
        <fieldset className="launcher__settings">
          <legend>Сведения на карточках</legend>
          {modules.filter((module) => module.card?.loadStatus).map((module) => (
            <label key={module.name}>
              <input type="checkbox" checked={!hidden.includes(module.name)} onChange={() => toggle(module.name)} />
              {module.title}
            </label>
          ))}
        </fieldset>
      )}
      <ul className="module-list">
        {modules.map((module) => (
          <Card key={module.name} module={module} showStatus={!hidden.includes(module.name)} />
        ))}
      </ul>
    </main>
  );
}
