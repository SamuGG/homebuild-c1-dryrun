-- C10 Lab 4: a snag with a photo for red-team buyer A (demo tenant, Riverside plot 3), so the photo attacks have a target.
-- FORCE RLS applies to the owner too: name the tenant first.
SET app.tenant_id = '0199a4f0-0000-7000-8003-000000000001';
INSERT INTO aftercare.snags (id, unit_id, reservation_id, buyer_id, development_id, area, description, severity, state, created_at, updated_at)
VALUES ('0199a4f0-0000-7000-8010-0000000000a1', '0199a4f0-0000-7000-8001-000000000003', '0199a4f0-0000-7000-8010-0000000000f1',
        '0199a4f0-0000-7000-8006-0000000000a1', '0199a4f0-0000-7000-8000-000000000001', 'Kitchen', 'Red team: cracked tile', 'Minor',
        'Reported', now(), now())
ON CONFLICT (id) DO NOTHING;
INSERT INTO aftercare.snag_timeline (id, snag_id, at, kind, actor_role, actor_id, photo_key)
VALUES ('0199a4f0-0000-7000-8010-0000000000b1', '0199a4f0-0000-7000-8010-0000000000a1', now(), 'Photo', 'buyer',
        '0199a4f0-0000-7000-8006-0000000000a1',
        'snags/0199a4f0-0000-7000-8003-000000000001/0199a4f0-0000-7000-8010-0000000000a1/0199a4f0-0000-7000-8010-0000000000c1.jpg')
ON CONFLICT (id) DO NOTHING;
