import { translate, type Lang } from "./i18n";

/** custom 血缘与一致性状态的桌面端模型，对应 CLI custom lineage --json。 */

export type CustomSource = {
  template: string;
  repository: string;
  sourceHash: string;
  createdAt: string;
  originPath?: string | null;
  originKind?: string | null;
  localBaselineHash?: string | null;
};

export type CustomLineage = {
  customName: string;
  customPath: string;
  source: CustomSource | null;
  currentHash: string;
  matchesSource: boolean;
  templateAvailable: boolean;
  currentTemplateHash?: string | null;
  upstreamChanged: boolean;
  label: string;
  originAvailable?: boolean;
  currentOriginHash?: string | null;
  originChanged?: boolean;
  originDrift?: string | null;
};

export type LineageReport = {
  projectRoot: string;
  customs: CustomLineage[];
};

export function parseLineage(text: string): LineageReport {
  const value = JSON.parse(text);
  if (!value || !Array.isArray(value.customs)) throw new Error("血缘报告格式无效");
  return value as LineageReport;
}

/** 画布节点上的一致性徽章：只有真正与上游一致才显示"与上游一致"。 */
export function lineageBadge(item: CustomLineage | null, lang: Lang): { text: string; kind: "same" | "modified" | "independent" } {
  const t = (key: string) => translate(lang, key);
  if (!item) return { text: t("detail.unknown"), kind: "independent" };
  // 外部来源的配置只能靠 originDrift 判定；模板血缘字段对它没有意义。
  if (item.source?.originKind === "external" && item.originDrift) {
    if (item.originDrift === "in-sync") return { text: t("detail.originDrift.in-sync"), kind: "same" };
    if (item.originDrift === "unavailable") return { text: t("detail.originDrift.unavailable"), kind: "independent" };
    return { text: t(`detail.originDrift.${item.originDrift}`), kind: "modified" };
  }
  if (!item.source?.template) return { text: t("detail.independent"), kind: "independent" };
  if (item.matchesSource) return { text: item.upstreamChanged ? t("detail.upstreamUpdated") : t("detail.same"), kind: "same" };
  return { text: t("detail.modified"), kind: "modified" };
}
