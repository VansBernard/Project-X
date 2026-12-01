# Project Deployment Guide

Complete guide for deploying Project X API and monitoring in production.

## Deployment Overview

Project X can be deployed to various platforms. This guide covers:
- [Render](#render-deployment) (Recommended for ease of use)
- [Railway](#railway-deployment)
- [Heroku](#heroku-deployment)
- [AWS](#aws-deployment)
- [Self-Hosted](#self-hosted-deployment)

## Pre-Deployment Checklist

- [ ] All tests passing: `npm run test`
- [ ] Linting passes: `npm run lint`
- [ ] Database schema validated: `npm run db:validate`
- [ ] Production .env configured securely
- [ ] All secrets stored in deployment platform
- [ ] Environment variables never committed to git
- [ ] Database backups configured
- [ ] SSL/TLS certificates configured
- [ ] Monitoring/logging configured
- [ ] Disaster recovery plan documented

## Render Deployment

The root [`render.yaml`](./render.yaml) Blueprint defines both the `project-x-api`
web service and the `project-x-admin` static site.

### 1. Create the Blueprint

1. In Render, choose **New + → Blueprint**.
2. Connect this GitHub repository and select the deployment branch.
3. Apply the Blueprint from the repository root.

The Blueprint does not create a database. Configure `DATABASE_URL` to use your
production or staging PostgreSQL database; the connection must include
`sslmode=require`.

### 2. Configure the API service

Set these variables on **project-x-api** in Render. Use the actual URLs Render
assigns to the API and admin services:

```env
NODE_ENV=production
DATABASE_URL=<PostgreSQL connection string with sslmode=require>
WEB_ORIGIN=https://<your-admin-service>.onrender.com
PAYMENT_PORTAL_BASE_URL=https://<your-api-service>.onrender.com
JWT_ACCESS_SECRET=<your-secret>
JWT_REFRESH_SECRET=<your-secret>
PAYSTACK_SECRET_KEY=<Paystack secret key>
PAYSTACK_PUBLIC_KEY=<Paystack public key>
PAYSTACK_MODE=test
PAYMENT_LINK_SECRET=<random-secret-at-least-32-characters>
LICENSE_PRIVATE_KEY_PEM_BASE64=<your-key>
LICENSE_PUBLIC_KEY_PEM_BASE64=<your-key>
LICENSE_KEY_ID=default
RECOVERY_PRIVATE_KEY_PEM_BASE64=<your-key>
RECOVERY_KEY_ID=recovery-2026
BREVO_API_KEY=<Brevo-transactional-API-key>
EMAIL_FROM=Project X <no-reply@your-verified-domain.com>
```

This Blueprint is configured for **staging**: keep `NODE_ENV=production`, set
`PAYSTACK_MODE=test`, and use the matching Paystack test key pair. The app
retains production safeguards while using test payments. For real payments,
change the mode to `live` and use the matching live key pair. Never paste keys
into chat or commit them.

`JWT_ACCESS_SECRET`, `JWT_REFRESH_SECRET`, and `PAYMENT_LINK_SECRET` must be
strong, unique secrets; `PAYMENT_LINK_SECRET` must be at least 32 characters.
The license and recovery private keys must be Base64-encoded values for their
matching key pairs. Set `BREVO_API_KEY` and `EMAIL_FROM` on the API service,
not the static admin service. In Brevo, enable transactional email and verify
the sender address/domain used by `EMAIL_FROM`.

### 3. Configure the admin site

Set these build-time variables on **project-x-admin**:

```env
VITE_API_URL=https://<your-api-service>.onrender.com
VITE_DEALER_SLUG=<your-dealer-slug>
```

`VITE_DEALER_SLUG` should match an existing dealer; do not leave the default
development slug for a real deployment.

### 4. Deploy and verify

The Blueprint builds each service with its configured command. Prisma
migrations run in the API's pre-deploy command; do not add migrations to the
API start command or run the development seed in production.

After setting environment variables, deploy both services and check the API
health check at `https://<your-api-service>.onrender.com/api/v1/health`. Check
the admin service URL and confirm it can reach that API.

For Supabase, use the direct PostgreSQL connection string from the project
settings and include `sslmode=require`. Keep the API and migrations pointed at
the same database.

### Monitoring in Render

- **Logs**: Real-time logs visible in dashboard
- **Metrics**: CPU, memory, restart count
- **Health Checks**: Configure in service settings
- **Alerts**: Set up email alerts for failures

## Railway Deployment

Railway offers simple full-stack deployment with built-in databases.

### 1. Connect Repository

1. Go to [railway.app](https://railway.app)
2. Create account or log in
3. Click "New Project" → "Deploy from GitHub"
4. Authorize and select repository

### 2. Configure Service

```yaml
# railway.toml (create in root)
[build]
builder = "nixpacks"

[deploy]
startCommand = "cd apps/api && npm start"
```

### 3. Add PostgreSQL Plugin

1. Click "Add" → search "Postgres"
2. Click "Postgres"
3. Railway automatically links DATABASE_URL

### 4. Set Environment Variables

Click on service → "Variables":

```
NODE_ENV=production
JWT_ACCESS_SECRET=<your-secret>
JWT_REFRESH_SECRET=<your-secret>
PAYSTACK_SECRET_KEY=sk_live_xxxxx
...
```

### 5. Deploy

Push to GitHub → Railway automatically deploys on push

## Heroku Deployment

### 1. Install Heroku CLI

```bash
npm install -g heroku
heroku login
```

### 2. Create Heroku App

```bash
heroku create project-x-api
```

### 3. Add PostgreSQL

```bash
heroku addons:create heroku-postgresql:standard-0 -a project-x-api
```

### 4. Set Environment Variables

```bash
heroku config:set NODE_ENV=production -a project-x-api
heroku config:set JWT_ACCESS_SECRET=<your-secret> -a project-x-api
heroku config:set PAYSTACK_SECRET_KEY=sk_live_xxxxx -a project-x-api
# ... set all other variables
```

### 5. Create Procfile

```
# Procfile (in root)
web: cd apps/api && npm start
release: cd apps/api && npx prisma migrate deploy
```

### 6. Deploy

```bash
git push heroku main
```

## AWS Deployment

### 1. Create EC2 Instance

```bash
# SSH into instance
ssh -i your-key.pem ec2-user@your-instance-ip

# Install Node.js
curl -fsSL https://rpm.nodesource.com/setup_18.x | sudo bash -
sudo yum install -y nodejs

# Install PostgreSQL client
sudo yum install -y postgresql

# Clone repository
git clone <repo-url>
cd project-x
npm install
```

### 2. Setup PostgreSQL RDS

1. AWS Console → RDS → Create Database
2. Engine: PostgreSQL
3. Note the endpoint URL
4. Create security group for EC2 access

### 3. Configure Environment

```bash
# Create .env in apps/api
DATABASE_URL=postgresql://user:pass@rds-endpoint:5432/project_x
NODE_ENV=production
# ... other variables
```

### 4. Setup Systemd Service

```bash
# Create service file
sudo nano /etc/systemd/system/project-x.service

[Unit]
Description=Project X API
After=network.target

[Service]
User=ec2-user
WorkingDirectory=/home/ec2-user/project-x/apps/api
ExecStart=/usr/bin/node dist/server.js
Restart=always
Environment="NODE_ENV=production"

[Install]
WantedBy=multi-user.target

# Enable and start
sudo systemctl enable project-x
sudo systemctl start project-x
```

### 5. Setup Nginx Reverse Proxy

```bash
# Install Nginx
sudo yum install -y nginx

# Configure
sudo nano /etc/nginx/conf.d/project-x.conf

upstream project_x {
    server 127.0.0.1:4000;
}

server {
    listen 80;
    server_name api.example.com;

    location / {
        proxy_pass http://project_x;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection 'upgrade';
        proxy_set_header Host $host;
        proxy_cache_bypass $http_upgrade;
    }
}

# Enable and start
sudo systemctl enable nginx
sudo systemctl start nginx
```

### 6. Setup SSL (Let's Encrypt)

```bash
sudo yum install -y certbot python3-certbot-nginx
sudo certbot --nginx -d api.example.com
```

## Self-Hosted Deployment

For VPS or on-premises server:

### 1. Setup Server

```bash
# Update system
sudo apt update && sudo apt upgrade -y

# Install Node.js
curl -fsSL https://deb.nodesource.com/setup_18.x | sudo -E bash -
sudo apt install -y nodejs

# Install PostgreSQL
sudo apt install -y postgresql postgresql-contrib

# Install Nginx
sudo apt install -y nginx

# Install PM2
sudo npm install -g pm2
```

### 2. Configure PostgreSQL

```bash
sudo -u postgres psql

CREATE USER project_x WITH PASSWORD 'strong_password';
CREATE DATABASE project_x OWNER project_x;
GRANT ALL PRIVILEGES ON DATABASE project_x TO project_x;
\q
```

### 3. Setup Application

```bash
# Clone and setup
git clone <repo-url> /opt/project-x
cd /opt/project-x
npm install

# Configure environment
cp apps/api/.env.example apps/api/.env
# Edit .env with production values
sudo chown -R deploy:deploy /opt/project-x
```

### 4. Start with PM2

```bash
cd apps/api
pm2 start dist/server.js --name "project-x-api"
pm2 save
pm2 startup
```

### 5. Configure Nginx

```bash
# Create config
sudo tee /etc/nginx/sites-available/project-x > /dev/null <<EOF
upstream project_x {
    server 127.0.0.1:4000;
}

server {
    listen 80;
    server_name api.example.com;
    client_max_body_size 10M;

    location / {
        proxy_pass http://project_x;
        proxy_http_version 1.1;
        proxy_set_header Upgrade \$http_upgrade;
        proxy_set_header Connection 'upgrade';
        proxy_set_header Host \$host;
        proxy_set_header X-Real-IP \$remote_addr;
        proxy_set_header X-Forwarded-For \$proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto \$scheme;
        proxy_cache_bypass \$http_upgrade;
    }
}
EOF

# Enable site
sudo ln -s /etc/nginx/sites-available/project-x /etc/nginx/sites-enabled/

# Test and restart
sudo nginx -t
sudo systemctl restart nginx
```

### 6. Setup SSL

```bash
sudo apt install -y certbot python3-certbot-nginx
sudo certbot --nginx -d api.example.com
```

## Database Backups

### Automated Backups (Render/Railway)
- Automatic daily backups included
- 30-day retention
- Restore via dashboard

### Manual PostgreSQL Backup

```bash
# Backup
pg_dump -U project_x project_x > backup-$(date +%Y%m%d).sql

# Restore
psql -U project_x project_x < backup.sql

# Compressed backup
pg_dump -U project_x project_x | gzip > backup-$(date +%Y%m%d).sql.gz
```

## Monitoring & Logging

### Application Logging

```typescript
// Use structured logging
logger.info('User authenticated', { 
  userId: user.id, 
  timestamp: new Date()
});

// In production, integrate with:
// - Sentry (error tracking)
// - LogRocket (session replay)
// - DataDog (metrics)
// - New Relic (APM)
```

### Health Checks

```bash
# Test endpoint
curl https://api.example.com/api/v1/health

# Expected response
{
  "status": "ok",
  "timestamp": "2026-06-14T12:00:00.000Z"
}
```

### Uptime Monitoring

Configure monitoring with:
- Uptime Robot
- Pingdom
- New Relic Synthetics
- CloudWatch

## Scaling

### Horizontal Scaling (Multiple Instances)

For high traffic:
1. Use load balancer (AWS ELB, Nginx)
2. Multiple application instances
3. Shared PostgreSQL database
4. Redis for session management

### Vertical Scaling

For increased load:
1. Increase instance size
2. Increase PostgreSQL resources
3. Add caching layer (Redis)
4. Optimize database indexes

## Troubleshooting

### Service Won't Start

```bash
# Check logs
journalctl -u project-x -f

# Check node process
ps aux | grep node

# Restart
sudo systemctl restart project-x
```

### Database Connection Fails

```bash
# Test connection
psql -h <host> -U <user> -d project_x

# Check connection string
echo $DATABASE_URL

# Verify credentials
# Check security groups (AWS)
```

### Out of Memory

```bash
# Increase Node.js heap
NODE_OPTIONS="--max-old-space-size=2048" npm start

# Check memory usage
free -h
top
```

## Production Checklist

- [ ] HTTPS/SSL configured
- [ ] Database backups automated
- [ ] Monitoring configured
- [ ] Error tracking (Sentry) setup
- [ ] Performance monitoring active
- [ ] Security headers configured (Helmet)
- [ ] CORS properly configured
- [ ] Rate limiting enabled
- [ ] Secrets securely stored
- [ ] Firewall properly configured
- [ ] DDoS protection (if applicable)
- [ ] Regular dependency updates scheduled

---

**Last Updated**: June 2026
