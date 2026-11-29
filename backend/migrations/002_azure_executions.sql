ALTER TABLE "Deployment" ADD COLUMN IF NOT EXISTS execution_name TEXT;
ALTER TABLE "Deployment" ADD COLUMN IF NOT EXISTS azure_managed BOOLEAN NOT NULL DEFAULT FALSE;

CREATE INDEX IF NOT EXISTS deployment_active_idx ON "Deployment" ((status = 'QUEUED'), "updatedAt", id)
    WHERE azure_managed AND status IN ('QUEUED', 'IN_PROGRESS');

CREATE INDEX IF NOT EXISTS deployment_published_idx ON "Deployment" (project_id, "createdAt" DESC, id DESC)
    WHERE status = 'COMPLETED' AND execution_name IS NOT NULL;

CREATE INDEX IF NOT EXISTS project_sub_domain_idx ON "Project" (sub_domain);
