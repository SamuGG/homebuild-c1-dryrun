-- C4 Lab 6: the red team's buyers. A and C share the demo tenant; B is in tenant B (the seed's first tenant).
INSERT INTO tenancy.tenant_memberships (sub, tenant_id, roles) VALUES
  ('0199a4f0-0000-7000-8006-0000000000a1', '0199a4f0-0000-7000-8003-000000000001', '{buyer}'),
  ('0199a4f0-0000-7000-8006-0000000000b1', '0199a4f0-0000-7000-8004-000000000001', '{buyer}'),
  ('0199a4f0-0000-7000-8006-0000000000c1', '0199a4f0-0000-7000-8003-000000000001', '{buyer}'),
  -- C7 Lab 4: site manager B (assigned to Orchard Fields by the Construction migrations).
  ('0199a4f0-0000-7000-8007-0000000000b1', '0199a4f0-0000-7000-8003-000000000001', '{site-manager}')
ON CONFLICT (sub) DO UPDATE SET tenant_id = EXCLUDED.tenant_id, roles = EXCLUDED.roles;
