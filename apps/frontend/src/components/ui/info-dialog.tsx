"use client";

import * as React from "react";
import { Info, Lock, X, type LucideIcon } from "lucide-react";
import { Alert, AlertDescription } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogTitle } from "@/components/ui/dialog";
import { PRIVACY_TEXT, type MetricInfo } from "@/components/ui/metric-info";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";

interface InfoDialogProps {
  /** What the button is about, for example "usage": the button reads "About usage". */
  label: string;
  info: MetricInfo;
  /** The icon in the tile of the dialog header. */
  icon: LucideIcon;
}

const SectionHeading = ({ children }: { children: React.ReactNode }) => (
  <h3 className="mb-1.5 text-xs font-semibold text-subtle-foreground">{children}</h3>
);

const BulletList = ({ items }: { items: string[] }) => (
  <ul className="list-disc space-y-1 pl-4 text-sm text-muted-foreground">
    {items.map((item) => (
      <li key={item}>{item}</li>
    ))}
  </ul>
);

/**
 * The info dialog of a metric (docs/design-system/components.md, "Info dialog"): what the figure is for, its terms,
 * the data, how to read it, how it is calculated (collapsed) and a privacy line for the figure's data source.
 */
export function InfoDialog({ label, info, icon: Icon }: InfoDialogProps) {
  const [open, setOpen] = React.useState(false);
  const trigger = React.useRef<HTMLButtonElement>(null);
  const footerClose = React.useRef<HTMLButtonElement>(null);
  const buttonName = `About ${label}`;

  return (
    <>
      <Tooltip>
        <TooltipTrigger asChild>
          <Button
            ref={trigger}
            variant="ghost"
            size="icon-xs"
            aria-label={buttonName}
            className="text-subtle-foreground hover:bg-brand-soft hover:text-brand"
            onClick={() => setOpen(true)}
          >
            <Info aria-hidden="true" />
          </Button>
        </TooltipTrigger>
        <TooltipContent>{buttonName}</TooltipContent>
      </Tooltip>

      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent
          className="max-w-xl"
          onOpenAutoFocus={(event) => {
            event.preventDefault();
            footerClose.current?.focus();
          }}
          onCloseAutoFocus={(event) => {
            // There is no Radix trigger, so give the focus back to the button by hand.
            event.preventDefault();
            trigger.current?.focus();
          }}
        >
          <div className="flex items-start gap-3 px-4 pt-4 pb-3">
            <span className="flex size-8 shrink-0 items-center justify-center rounded-lg bg-brand-soft text-brand">
              <Icon className="size-4" aria-hidden="true" />
            </span>
            <div className="min-w-0 flex-1 space-y-1.5">
              <DialogTitle>{info.title}</DialogTitle>
              <DialogDescription>{info.lead}</DialogDescription>
            </div>
            <Tooltip>
              <TooltipTrigger asChild>
                <DialogClose asChild>
                  <Button variant="ghost" size="icon-sm" aria-label="Close">
                    <X aria-hidden="true" />
                  </Button>
                </DialogClose>
              </TooltipTrigger>
              <TooltipContent>Close (Esc)</TooltipContent>
            </Tooltip>
          </div>

          <div className="max-h-[60vh] space-y-4 overflow-y-auto px-4 py-1">
            <section>
              <SectionHeading>Use it to</SectionHeading>
              <BulletList items={info.useItTo} />
            </section>

            {info.callout && (
              <Alert variant="info" role="note">
                <Info aria-hidden="true" />
                <AlertDescription>{info.callout}</AlertDescription>
              </Alert>
            )}

            <section>
              <SectionHeading>What the terms mean</SectionHeading>
              <dl className="space-y-1.5 text-sm">
                {info.terms.map(({ term, meaning }) => (
                  <div key={term}>
                    <dt className="font-medium">{term}</dt>
                    <dd className="text-muted-foreground">{meaning}</dd>
                  </div>
                ))}
              </dl>
            </section>

            <section>
              <SectionHeading>About the data</SectionHeading>
              <BulletList items={info.aboutTheData} />
            </section>

            <section>
              <SectionHeading>Reading the figures</SectionHeading>
              <BulletList items={info.readingTheFigures} />
            </section>

            <Collapsible className="pb-3">
              <h3>
                <CollapsibleTrigger>How it is calculated</CollapsibleTrigger>
              </h3>
              <CollapsibleContent className="space-y-2 pt-1.5">
                <BulletList items={info.howItIsCalculated} />
                {info.formula && (
                  <code className="block rounded-md border bg-muted px-2.5 py-1.5 font-mono text-xs">
                    {info.formula}
                  </code>
                )}
              </CollapsibleContent>
            </Collapsible>
          </div>

          <div
            data-slot="info-dialog-privacy"
            className="flex items-start gap-2 bg-muted px-4 py-2 text-xs text-muted-foreground"
          >
            <Lock aria-hidden="true" className="mt-px size-3.5 shrink-0" />
            <p>{PRIVACY_TEXT[info.source]}</p>
          </div>

          <div data-slot="info-dialog-footer" className="flex justify-end gap-2 border-t px-4 py-3">
            <DialogClose asChild>
              <Button ref={footerClose}>Close</Button>
            </DialogClose>
          </div>
        </DialogContent>
      </Dialog>
    </>
  );
}
