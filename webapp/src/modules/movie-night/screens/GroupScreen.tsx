import { useCallback, useRef, useState, type ReactElement } from 'react';
import { useNavigate, useParams } from 'react-router';
import { ApiError } from '../../../platform/api';
import { useMainButton } from '../../../platform/buttons';
import { copyText } from '../../../platform/clipboard';
import { LoadErrorScreen, LoadingScreen } from '../../../platform/screens';
import { telegram } from '../../../platform/telegram';
import { movieNightApi, type GroupDto, type MemberDto } from '../api';
import { pluralMinutes } from '../plural';
import { toApiError, useLoad } from '../useLoad';
import { ACTION_FAILED, GroupNotFoundScreen, HOME, INVITES_DISABLED } from './common';

function memberLabel(m: MemberDto): string {
  return `${m.position}. ${m.displayName}${m.isMe ? ' (вы)' : ''}${m.isOwner ? ' — владелец' : ''}`;
}

const pad = (n: number): string => String(n).padStart(2, '0');
/** Локальное время устройства, 24 часа. */
function formatTime(iso: string): string {
  const d = new Date(iso);
  return `${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function GroupView(props: {
  group: GroupDto;
  onRefresh: () => Promise<void>;
  onGone: (e: ApiError) => void;
}): ReactElement {
  const { group, onRefresh, onGone } = props;
  const navigate = useNavigate();
  const [message, setMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [inviting, setInviting] = useState(false);
  const [fallback, setFallback] = useState<{ link: string; expiresAt: string } | null>(null);
  const invitingRef = useRef(false);
  const enabled = group.invites.enabled;
  const shareText = `Присоединяйся к группе «${group.name}» в Киновечере`;
  const disabled = busy || inviting;

  useMainButton(
    enabled
      ? { text: 'Пригласить', loading: inviting, onClick: () => void share() }
      : null,
  );

  const fail = async (e: unknown): Promise<void> => {
    const err = toApiError(e);
    if (err?.status === 404 && err.code === 'movienight_group_not_found') {
      onGone(err);
    } else if (err?.status === 403) {
      setMessage(err.title);
      await onRefresh();
    } else if (err?.status === 404 && err.code === 'movienight_member_not_found') {
      await onRefresh();
    } else {
      setMessage(ACTION_FAILED);
    }
  };

  const run = async (action: () => Promise<void>): Promise<void> => {
    if (busy) return;
    setBusy(true);
    setMessage(null);
    try {
      await action();
    } catch (e) {
      await fail(e);
    } finally {
      setBusy(false);
    }
  };

  const inviteFailed = async (e: unknown): Promise<void> => {
    const err = toApiError(e);
    if (err?.status === 404 && err.code === 'movienight_group_not_found') {
      onGone(err);
    } else if (err?.status === 503 && err.code === 'movienight_invites_disabled') {
      setMessage(INVITES_DISABLED);
      await onRefresh();
    } else {
      setMessage(ACTION_FAILED);
    }
  };

  const startInvite = (): boolean => {
    if (invitingRef.current) return false;
    invitingRef.current = true;
    setInviting(true);
    setMessage(null);
    setFallback(null);
    return true;
  };

  const endInvite = (): void => {
    invitingRef.current = false;
    setInviting(false);
  };

  // copyText вызывается синхронно в обработчике нажатия (до первого await) — иначе WebView
  // теряет user activation и запись в буфер отклоняется.
  const copy = async (): Promise<void> => {
    if (!startInvite()) return;
    const created = movieNightApi.createInvite(group.id);
    const copied = copyText(created.then((i) => i.miniAppLink));
    try {
      const invite = await created;
      const ok = await copied;
      reportCopy(invite.miniAppLink, invite.expiresAt, ok);
    } catch (e) {
      await inviteFailed(e);
    } finally {
      endInvite();
    }
  };

  const reportCopy = (link: string, expiresAt: string, ok: boolean): void => {
    const until = formatTime(expiresAt);
    if (ok) {
      setMessage(`Ссылка скопирована. Действует до ${until}.`);
      telegram.haptic.notification('success');
    } else {
      setMessage(`Не удалось скопировать — выделите ссылку и скопируйте вручную. Действует до ${until}.`);
      setFallback({ link, expiresAt });
    }
  };

  const copyAgain = async (): Promise<void> => {
    if (fallback === null || invitingRef.current) return;
    const { link, expiresAt } = fallback;
    const ok = await copyText(link);
    if (ok) setFallback(null);
    reportCopy(link, expiresAt, ok);
  };

  const share = async (): Promise<void> => {
    if (!startInvite()) return;
    try {
      const invite = await movieNightApi.createInvite(group.id);
      telegram.shareUrl(invite.miniAppLink, shareText);
      setMessage(`Ссылка действует до ${formatTime(invite.expiresAt)}.`);
    } catch (e) {
      await inviteFailed(e);
    } finally {
      endInvite();
    }
  };

  const leave = async (): Promise<void> => {
    const next = group.members.find((m) => m.position === 2);
    const text =
      group.isOwner && next
        ? `Выйти из группы «${group.name}»? Владельцем станет ${next.displayName}.`
        : `Выйти из группы «${group.name}»?`;
    if (!(await telegram.showConfirm(text))) return;
    await run(async () => {
      await movieNightApi.leaveGroup(group.id);
      void navigate(HOME, { replace: true });
    });
  };

  const kick = async (m: MemberDto): Promise<void> => {
    if (!(await telegram.showConfirm(`Исключить ${m.displayName} из группы?`))) return;
    await run(async () => {
      await movieNightApi.removeMember(group.id, m.userId);
      await onRefresh();
    });
  };

  return (
    <main className="screen">
      <h1 className="screen__title">{group.name}</h1>
      {message && (
        <p className="notice" role="status">
          {message}
        </p>
      )}
      <section className="mn-section">
        <h2 className="mn-section__title">Участники</h2>
        <ul className="mn-members">
          {group.members.map((m) => (
            <li key={m.userId} className="mn-members__item">
              <span>{memberLabel(m)}</span>
              {group.isOwner && !m.isMe && (
                <button type="button" className="mn-link mn-link--danger" disabled={disabled} onClick={() => void kick(m)}>
                  Исключить
                </button>
              )}
            </li>
          ))}
        </ul>
        <p className="screen__text">Порядок — по времени вступления</p>
      </section>
      {enabled && (
        <section className="mn-section">
          <h2 className="mn-section__title">Пригласить в группу</h2>
          <p className="screen__text">
            Ссылка создаётся при нажатии и действует {pluralMinutes(group.invites.lifetimeMinutes)}.
          </p>
          {fallback !== null && (
            <>
              <p className="mn-invite__link">{fallback.link}</p>
              <button type="button" className="mn-btn" disabled={disabled} onClick={() => void copyAgain()}>
                Скопировать ещё раз
              </button>
            </>
          )}
          <div className="mn-actions">
            <button type="button" className="mn-btn" disabled={disabled} onClick={() => void copy()}>
              Скопировать ссылку
            </button>
            <button type="button" className="mn-btn" disabled={disabled} onClick={() => void share()}>
              Поделиться
            </button>
          </div>
        </section>
      )}
      <section className="mn-actions">
        {!enabled && <p className="screen__text">{INVITES_DISABLED}</p>}
        {group.isOwner && (
          <>
            <button
              type="button"
              className="mn-btn"
              disabled={disabled}
              onClick={() => void navigate(`/movienight/groups/${encodeURIComponent(group.id)}/rename`)}
            >
              Переименовать
            </button>
          </>
        )}
        <button type="button" className="mn-btn mn-btn--danger" disabled={disabled} onClick={() => void leave()}>
          Выйти из группы
        </button>
      </section>
    </main>
  );
}

export function GroupScreen(): ReactElement {
  const { id = '' } = useParams();
  const load = useCallback(() => movieNightApi.getGroup(id), [id]);
  const { state, setState, reload } = useLoad(load);

  const refresh = useCallback(async (): Promise<void> => {
    try {
      setState({ status: 'ready', data: await movieNightApi.getGroup(id) });
    } catch (e) {
      const err = toApiError(e);
      if (err?.status === 404) setState({ status: 'error', error: err });
    }
  }, [id, setState]);

  if (state.status === 'loading') return <LoadingScreen />;
  if (state.status === 'error') {
    if (state.error?.status === 404) return <GroupNotFoundScreen />;
    return <LoadErrorScreen onRetry={reload} />;
  }
  return (
    <GroupView
      group={state.data}
      onRefresh={refresh}
      onGone={(error) => setState({ status: 'error', error })}
    />
  );
}
