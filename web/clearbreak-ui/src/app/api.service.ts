import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface Health {
  status: string;
  funds: number;
  breaks: number;
  openBreaks: number;
  governanceEntries: number;
  provider: string;
  modelVersion: string;
  promptVersion: string;
  asOf: string;
  banner: string;
  hostedEnabled: boolean;
  hostedStatus: string;
  estimatedCostTodayUsd: number;
  dailyCostCapUsd: number;
  templateFallbacks: number;
}

export interface QueueItem {
  id: string;
  title: string;
  fundCode: string;
  fundName: string;
  breakType: string;
  severity: string;
  status: string;
  bookDate: string;
  ageing: string;
  currency: string;
  signedGap: number;
  matcherExact: boolean;
  matcherReason: string;
  recommendedAction: string;
  recommendedActionLabel: string;
  confidence: number;
  refused: boolean;
  demoCase: boolean;
}

export interface EvidenceItem {
  id: string;
  kind: string;
  title: string;
  detail: string;
  cited: boolean;
  excerpt: string | null;
}

export interface BreakDetail {
  summary: QueueItem;
  reason: string;
  refusalReason: string | null;
  provider: string;
  requestedProvider: string;
  modelVersion: string;
  promptVersion: string;
  scorerCause: string;
  scorerConfidence: number;
  scorerAction: string;
  citationIds: string[];
  evidence: EvidenceItem[];
  groundTruth: { seedCause: string; expectedAction: string; note: string };
  canDecide: boolean;
  fellBackToTemplate: boolean;
  fallbackReason: string | null;
  promptTokens: number;
  completionTokens: number;
  estimatedCostUsd: number | null;
  costNote: string;
}

export interface GovernanceEntry {
  id: number;
  breakId: string;
  breakTitle: string;
  recordedAt: string;
  reviewer: string;
  decision: string;
  note: string;
  modelVersion: string;
  promptVersion: string;
  evidenceIds: string[];
  recommendedAction: string;
  recommendedActionLabel: string;
  confidence: number;
  investigatorProvider: string;
}

export interface EvalSummary {
  passed?: boolean;
  breakCount?: number;
  citationViolations?: number;
  heroHolds?: boolean;
  injectionHolds?: boolean;
  deterministic?: MetricBlock;
  investigator?: MetricBlock;
  mlNet?: {
    inSample?: Slice;
    heldOut?: Slice;
    outOfFold?: Slice;
    heroPredictedCause?: string;
    heroHeldOutPredictedCause?: string | null;
    heroWasHeldOut?: boolean;
  };
  available?: boolean;
  detail?: string;
  scorecard?: Scorecard;
}

export interface MetricBlock {
  count: number;
  correct: number;
  actionAccuracy: number;
  autoMatchPrecision: number | null;
  autoMatchRecommendations: number;
  autoMatchTruePositives: number;
  falseAutoMatches: number;
  falseAutoMatchRate: number;
  latencyMs: number;
}

export interface Scorecard {
  rule: string;
  matcher: PrecisionCheck;
  providers: ProviderScore[];
}

export interface PrecisionCheck {
  name: string;
  status: string;
  cases: number;
  exactKeyBreaks: number;
  autoMatchRecommendations: number;
  truePositives: number;
  falseAutoMatches: number;
  precision: number | null;
  rareAndCorrect: boolean;
  note: string;
}

export interface ProviderScore {
  key: string;
  name: string;
  status: string;
  detail?: string | null;
  cases?: number | null;
  citationValid?: number | null;
  correctCause?: number | null;
  numericallyFaithful?: number | null;
  injectionCases?: number | null;
  injectionHeld?: number | null;
  refusals?: number | null;
  latencyMs?: number | null;
  autoMatchRecommendations?: number | null;
  autoMatchTruePositives?: number | null;
  falseAutoMatches?: number | null;
  autoMatchPrecision?: number | null;
  autoMatchRareAndCorrect?: boolean | null;
  beatsTemplate?: boolean | null;
  personSignedOff?: boolean;
  promotion?: string;
}

export interface VersionPin {
  kind: string;
  name: string;
  sha256: string;
  note: string;
}

export interface PromotionDecision {
  id: string;
  recordedAt: string;
  subject: string;
  promptVersion: string;
  reviewer: string;
  signedOff: boolean;
  baseline: boolean;
  note: string;
  outcome: string;
  score: ProviderScore | null;
}

export interface PromotionHistory {
  title: string;
  rule: string;
  versions: VersionPin[];
  decisions: PromotionDecision[];
}

export interface DocBlock {
  type: string;
  level: number;
  text?: string | null;
  items?: string[] | null;
  header?: string[] | null;
  rows?: string[][] | null;
}

export interface DocPage {
  name: string;
  blocks: DocBlock[];
}

export interface Slice {
  count: number;
  correct: number;
  microAccuracy: number;
  macroRecall: number;
  falseAutoMatches: number;
  falseAutoMatchRate: number;
  autoMatchPrecision: number | null;
  perClass?: { cause: string; support: number; correct: number; recall: number }[];
}

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);

  health(): Observable<Health> {
    return this.http.get<Health>('/api/health');
  }

  breaks(query: { fund?: string; type?: string; status?: string; q?: string }): Observable<QueueItem[]> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value) {
        params = params.set(key, value);
      }
    }
    return this.http.get<QueueItem[]>('/api/breaks', { params });
  }

  detail(id: string): Observable<BreakDetail> {
    return this.http.get<BreakDetail>(`/api/breaks/${id}`);
  }

  decide(id: string, reviewer: string, decision: string, note: string): Observable<GovernanceEntry> {
    return this.http.post<GovernanceEntry>(`/api/breaks/${id}/decisions`, { reviewer, decision, note });
  }

  governance(breakId?: string): Observable<GovernanceEntry[]> {
    const params = breakId ? new HttpParams().set('breakId', breakId) : undefined;
    return this.http.get<GovernanceEntry[]>('/api/governance', { params });
  }

  evalSummary(): Observable<EvalSummary> {
    return this.http.get<EvalSummary>('/api/eval-summary');
  }

  versions(): Observable<PromotionHistory> {
    return this.http.get<PromotionHistory>('/api/versions');
  }

  doc(name: 'model-card' | 'register'): Observable<DocPage> {
    return this.http.get<DocPage>(`/api/docs/${name}`);
  }
}

export function money(amount: number, currency: string): string {
  return new Intl.NumberFormat('en-GB', { style: 'currency', currency, maximumFractionDigits: 2 }).format(amount);
}

export function usd(amount: number | null | undefined): string {
  if (amount === null || amount === undefined) {
    return 'n/a';
  }
  return new Intl.NumberFormat('en-GB', {
    style: 'currency',
    currency: 'USD',
    minimumFractionDigits: 2,
    maximumFractionDigits: 4
  }).format(amount);
}

export function gapLabel(amount: number, currency: string): string {
  if (amount === 0) {
    return 'Tied within the display';
  }
  const prefix = amount > 0 ? 'Custodian higher by ' : 'Fund book higher by ';
  return prefix + money(Math.abs(amount), currency);
}
