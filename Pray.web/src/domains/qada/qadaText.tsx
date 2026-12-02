import { Fragment, type ReactNode } from "react";
import { cn } from "@/lib/utils";

/** Numbers, dates and counts are LTR data: isolate them inside RTL text. */
export function Num({ value, className }: { value: ReactNode; className?: string }) {
  return <bdi dir="ltr" className={cn("tabular-nums", className)}>{value}</bdi>;
}

/** Fills "{n}"-style placeholders with isolated values. */
export function fill(template: string, values: Record<string, ReactNode>): ReactNode {
  const parts = template.split(/(\{\w+\})/g);
  return parts.map((part, index) => {
    const match = /^\{(\w+)\}$/.exec(part);
    return match && match[1] in values
      ? <Num key={index} value={values[match[1]]} />
      : <Fragment key={index}>{part}</Fragment>;
  });
}
