/** 仓库优先工作台的领域模型，对应 CLI 的 --json 输出。 */

export type Repo = {
  id: string;
  repository: string;
  branch: string;
  path: string;
  official: boolean;
  hasTemplatesDirectory: boolean;
  lastSyncedAt?: string | null;
  currentBranch?: string | null;
  dirty: boolean;
  ahead: number;
  behind: number;
  templateCount: number;
  head?: string | null;
  error?: string | null;
};

export type TemplateFile = { name: string; size: number };

export type RepoTemplate = {
  name: string;
  path: string;
  files: TemplateFile[];
  tags: string[];
  managed?: boolean | null;
};

export type RepoStatus = {
  success: boolean;
  repositoryId: string;
  branch: string;
  head: string;
  dirty: boolean;
  ahead: number;
  behind: number;
  changes: string[];
  logs: string[];
};

export type RepoAddResult = {
  success: boolean;
  repository?: Repo | null;
  logs: string[];
};

export type RepoCommitResult = {
  success: boolean;
  pushed: boolean;
  commitHash: string;
  logs: string[];
};

export type DriftKind = "Same" | "Modified" | "Added" | "Removed";

export type DriftFile = {
  file: string;
  kind: DriftKind;
  customSize: number;
  imageSize: number;
};

export type DriftReport = {
  projectRoot: string;
  customName: string;
  imageName: string;
  createdAt: string;
  hasDrift: boolean;
  files: DriftFile[];
  error?: string | null;
};

export type ProjectDrift = {
  projectRoot: string;
  snapshots: DriftReport[];
  driftCount: number;
};

/** 官方仓库只读；自有仓库可编辑。该判定来自 CLI，前端只做展示。 */
export function canEditRepo(repo: Repo | null): boolean {
  return repo != null && !repo.official;
}

/** 对 CLI 输出做基本形状校验，避免把日志文本当成数据渲染。 */
export function parseRepoList(text: string): Repo[] {
  const value = JSON.parse(text);
  if (!Array.isArray(value)) throw new Error("仓库列表格式无效");
  return value as Repo[];
}

export function parseRepoTemplates(text: string): RepoTemplate[] {
  const value = JSON.parse(text);
  if (!Array.isArray(value)) throw new Error("模板列表格式无效");
  return value as RepoTemplate[];
}

export function parseDrift(text: string): ProjectDrift {
  const value = JSON.parse(text);
  if (!value || typeof value !== "object" || !Array.isArray(value.snapshots)) {
    throw new Error("漂移报告格式无效");
  }
  return value as ProjectDrift;
}

/** 模板文件：Dockerfile / compose.yaml / .env 是 Deck 识别的三个核心文件。 */
const CORE_FILES = ["Dockerfile", "compose.yaml", ".env"];

export function coreFilesOf(template: RepoTemplate): TemplateFile[] {
  return CORE_FILES.map((name) => template.files.find((file) => file.name === name))
    .filter((file): file is TemplateFile => file != null);
}

export function otherFilesOf(template: RepoTemplate): TemplateFile[] {
  return template.files.filter((file) => !CORE_FILES.includes(file.name));
}
