import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react';
import { useAppLabels } from '@/hooks/useAppLabels';

type Failure = { message: string; retry: () => void };
type Reporter = { report: (key: string, message: string, retry: () => void) => void; clear: (key: string) => void };
const ProjectionFailures = createContext<Reporter | null>(null);
export const useProjectionFailures = () => useContext(ProjectionFailures);
export function isUnsupportedBackendError(message: string): boolean {
  return /unknown.*(?:method|operation|rpc)|unsupported|not implemented|does not implement|not supported/i.test(message);
}

// Keep the failed route mounted so its query can be retried, but replace its
// empty/skeleton presentation with a visible, localized failure state.
export function ProjectionBoundary({children}: {children: ReactNode}) {
  const L=useAppLabels();
  const [failures,setFailures]=useState<Record<string,Failure>>({});
  const report=useCallback((key:string,message:string,retry:()=>void)=>setFailures(current=>({...current,[key]:{message,retry}})),[]);
  const clear=useCallback((key:string)=>setFailures(current=>{if(!(key in current))return current;const next={...current};delete next[key];return next;}),[]);
  const reporter=useMemo(()=>({report,clear}),[report,clear]);
  const failure=Object.values(failures)[0];
  return <ProjectionFailures.Provider value={reporter}>
    <div hidden={Boolean(failure)}>{children}</div>
    {failure ? <div role="alert" data-selector-name="feature:unavailable" className="mx-auto my-8 flex max-w-xl flex-col gap-4 rounded-2xl border border-border bg-card p-6 text-center">
      <h2 className="text-lg font-semibold">{L(isUnsupportedBackendError(failure.message)?'featureUnsupportedInBackend':'featureLoadingFailed')}</h2>
      <button type="button" className="self-center rounded-xl bg-primary px-5 py-2 text-primary-foreground" onClick={failure.retry}>{L('errorTryAgain')}</button>
    </div> : null}
  </ProjectionFailures.Provider>;
}
