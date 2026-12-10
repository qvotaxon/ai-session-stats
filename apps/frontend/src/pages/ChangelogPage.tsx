import { Link } from "@tanstack/react-router";
import { ArrowLeft } from "lucide-react";
import changelog from "../../../../CHANGELOG.md?raw";
import { MarkdownView } from "@/common/MarkdownView";
import { PageHeader } from "@/components/layout/PageHeader";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";

// A release is a card-title-sized heading, so the page title stays the largest text (foundations.md, typography).
const RELEASE_HEADINGS =
  "[&_h2]:mt-5 [&_h2]:mb-2 [&_h2]:text-[13px] [&_h3]:mt-3 [&_h3]:mb-1 [&_h3]:text-xs [&_h3]:font-medium [&_h3]:text-subtle-foreground";

const ChangelogPage = () => (
  <div className="space-y-3">
    <PageHeader
      title="Changelog"
      description="Release history included with this build. Available offline; newer releases appear after updating the app."
      actions={
        <Button variant="outline" asChild>
          <Link to="/settings">
            <ArrowLeft aria-hidden /> Back to settings
          </Link>
        </Button>
      }
    />
    <Card className="max-w-3xl gap-0 rounded-lg py-0 shadow-none">
      <MarkdownView className={`p-3 text-[13px] ${RELEASE_HEADINGS}`}>
        {changelog.replace(/^# Changelog\r?\n+/, "")}
      </MarkdownView>
    </Card>
  </div>
);

export default ChangelogPage;
