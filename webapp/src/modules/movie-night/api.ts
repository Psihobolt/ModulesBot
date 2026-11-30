import { api } from '../../platform/api';

export type CreateGroupRequest = { name: string };
export type RenameGroupRequest = { name: string };
export type GroupSummaryDto = { id: string; name: string; memberCount: number; isOwner: boolean };
export type MemberDto = {
  userId: number;
  displayName: string;
  username: string | null;
  position: number;
  joinedAt: string;
  isMe: boolean;
  isOwner: boolean;
};
export type InviteLinkDto = { code: string; miniAppLink: string; botLink: string; expiresAt: string };
export type GroupInvitesDto = { enabled: boolean; lifetimeMinutes: number };
export type GroupDto = {
  id: string;
  name: string;
  createdAt: string;
  ownerId: number;
  isOwner: boolean;
  members: MemberDto[];
  invites: GroupInvitesDto;
};
export type InvitePreviewDto = {
  groupName: string;
  memberNames: string[];
  memberCount: number;
  alreadyMember: boolean;
  groupId: string | null;
};
export type JoinResultDto = { joined: boolean; group: GroupDto };

export type TitleKind = 'movie' | 'series';
export type SearchItemDto = {
  source: 'tmdb';
  kind: TitleKind;
  externalId: string;
  title: string;
  originalTitle: string | null;
  year: number | null;
  posterFile: string | null;
  inCollection: boolean;
};
export type CatalogSearchDto = { items: SearchItemDto[] };
export type TitleDto = {
  id: string;
  kind: TitleKind;
  title: string;
  originalTitle: string | null;
  year: number | null;
  genres: string[];
  runtimeMinutes: number | null;
  episodeRuntimeMinutes: number | null;
  seasonCount: number | null;
  overview: string | null;
  posterFile: string | null;
  inCollection: boolean;
  addedAt: string | null;
};
export type CollectionItemDto = {
  titleId: string;
  kind: TitleKind;
  title: string;
  year: number | null;
  posterFile: string | null;
  addedAt: string;
};
export type AddToCollectionResultDto = { added: boolean; item: CollectionItemDto };
export type PosterSize = 'w154' | 'w342';

const group = (id: string): string => `/movienight/groups/${encodeURIComponent(id)}`;
const invite = (code: string): string => `/movienight/invites/${encodeURIComponent(code)}`;

export const movieNightApi = {
  listGroups: () => api.get<GroupSummaryDto[]>('/movienight/groups'),
  createGroup: (req: CreateGroupRequest) => api.post<GroupDto>('/movienight/groups', req),
  getGroup: (id: string) => api.get<GroupDto>(group(id)),
  renameGroup: (id: string, req: RenameGroupRequest) => api.put<GroupDto>(`${group(id)}/name`, req),
  createInvite: (id: string) => api.post<InviteLinkDto>(`${group(id)}/invites`),
  removeMember: (id: string, userId: number) => api.del<void>(`${group(id)}/members/${userId}`),
  leaveGroup: (id: string) => api.post<void>(`${group(id)}/leave`),
  getInvite: (code: string) => api.get<InvitePreviewDto>(invite(code)),
  joinByInvite: (code: string) => api.post<JoinResultDto>(`${invite(code)}/join`),
  search: (query: string) => api.get<CatalogSearchDto>(`/movienight/catalog/search?query=${encodeURIComponent(query)}`),
  getTmdbTitle: (kind: TitleKind, tmdbId: string) =>
    api.get<TitleDto>(`/movienight/catalog/tmdb/${kind}/${encodeURIComponent(tmdbId)}`),
  getTitle: (id: string) => api.get<TitleDto>(`/movienight/catalog/titles/${encodeURIComponent(id)}`),
  listCollection: () => api.get<CollectionItemDto[]>('/movienight/collection'),
  addToCollection: (titleId: string) =>
    api.put<AddToCollectionResultDto>(`/movienight/collection/${encodeURIComponent(titleId)}`),
  removeFromCollection: (titleId: string) =>
    api.del<void>(`/movienight/collection/${encodeURIComponent(titleId)}`),
  poster: (size: PosterSize, file: string) =>
    api.getBlob(`/movienight/posters/${size}/${encodeURIComponent(file)}`),
};
