import * as fs from 'fs';
import * as path from 'path';
import * as cdk from 'aws-cdk-lib';
import { Construct } from 'constructs';
import * as acm from 'aws-cdk-lib/aws-certificatemanager';
import * as dynamodb from 'aws-cdk-lib/aws-dynamodb';
import * as ec2 from 'aws-cdk-lib/aws-ec2';
import * as ecs from 'aws-cdk-lib/aws-ecs';
import * as ecsPatterns from 'aws-cdk-lib/aws-ecs-patterns';
import * as ecrAssets from 'aws-cdk-lib/aws-ecr-assets';
import * as elbv2 from 'aws-cdk-lib/aws-elasticloadbalancingv2';
import * as gamelift from 'aws-cdk-lib/aws-gamelift';
import * as iam from 'aws-cdk-lib/aws-iam';
import * as logs from 'aws-cdk-lib/aws-logs';
import * as route53 from 'aws-cdk-lib/aws-route53';
import * as route53Targets from 'aws-cdk-lib/aws-route53-targets';
import * as s3 from 'aws-cdk-lib/aws-s3';
import * as secretsmanager from 'aws-cdk-lib/aws-secretsmanager';

export interface VaesenTestStackProps extends cdk.StackProps {
  /** Route 53 hosted zone the API's address is a record in. */
  zoneName: string;
  apiDomainName: string;
  /** The voice server (LiveKit) as game clients and the NPC director reach it. */
  voiceDomainName: string;
  /** The NPC director as game servers reach it. */
  directorDomainName: string;
  tableName: string;
}

const repoRoot = path.join(__dirname, '..', '..');

/**
 * The key the API asks every caller for (Access:Key). The game sends ApiAccessKey from DefaultGame.ini, so that file
 * is where it is kept: changing it there needs a deploy here and a new client and server build.
 */
function readApiAccessKey(): string {
  const ini = fs.readFileSync(path.join(repoRoot, 'VaesenGame', 'Config', 'DefaultGame.ini'), 'utf8');
  const key = /^ApiAccessKey=(.+)$/m.exec(ini)?.[1].trim();
  if (!key) {
    throw new Error('ApiAccessKey is not set in VaesenGame/Config/DefaultGame.ini.');
  }
  return key;
}

export class VaesenTestStack extends cdk.Stack {
  constructor(scope: Construct, id: string, props: VaesenTestStackProps) {
    super(scope, id, props);

    // ---- Data: the single table of VaesenAPI/docs/DynamoDB.md -------------------------------------------------
    const table = new dynamodb.Table(this, 'Table', {
      tableName: props.tableName,
      partitionKey: { name: 'PK', type: dynamodb.AttributeType.STRING },
      sortKey: { name: 'SK', type: dynamodb.AttributeType.STRING },
      billingMode: dynamodb.BillingMode.PAY_PER_REQUEST,
      pointInTimeRecoverySpecification: { pointInTimeRecoveryEnabled: true },
      removalPolicy: cdk.RemovalPolicy.RETAIN,
    });
    table.addGlobalSecondaryIndex({
      indexName: 'GSI1',
      partitionKey: { name: 'GSI1PK', type: dynamodb.AttributeType.STRING },
      sortKey: { name: 'GSI1SK', type: dynamodb.AttributeType.STRING },
      projectionType: dynamodb.ProjectionType.ALL,
    });

    // ---- GameLift: the API places worlds on this alias; Scripts\DeployServer.ps1 points it at the current fleet --
    // CloudFormation creates it pointing nowhere and never changes it afterwards, so the script's fleet stays.
    const alias = new gamelift.CfnAlias(this, 'ServerAlias', {
      name: 'vaesen-test',
      description: 'The fleet Vaesen.Api (test) creates world sessions on. Repointed by Scripts/DeployServer.ps1.',
      routingStrategy: { type: 'TERMINAL', message: 'No game server fleet has been deployed yet.' },
    });

    // ---- API: one Fargate task behind a load balancer, in public subnets (no NAT gateway to pay for) -------------
    const vpc = new ec2.Vpc(this, 'Vpc', {
      maxAzs: 2,
      natGateways: 0,
      subnetConfiguration: [{ name: 'public', subnetType: ec2.SubnetType.PUBLIC, cidrMask: 24 }],
    });
    const cluster = new ecs.Cluster(this, 'Cluster', { vpc });

    // Signs the dev login's tokens. Generated here, so it is not the well-known one in appsettings.Development.json.
    const signingKey = new secretsmanager.Secret(this, 'DevSigningKey', {
      description: 'Vaesen.Api (test): signing key of the dev login tokens (Dev:SigningKey).',
      generateSecretString: { passwordLength: 64, excludePunctuation: true },
    });

    const zone = route53.HostedZone.fromLookup(this, 'Zone', { domainName: props.zoneName });

    // Signs voice join tokens (Voice:ApiSecret) and is the voice server's key; the NPC director joins with it too.
    const voiceKeyName = 'vaesen-test';
    const voiceSecret = new secretsmanager.Secret(this, 'VoiceSecret', {
      description: 'Vaesen (test): the secret of the voice server key "vaesen-test".',
      generateSecretString: { passwordLength: 48, excludePunctuation: true },
    });

    // The store's sign-in and payment provider. Both are optional: without "auth0Domain" nobody can sign in to the
    // store, and without "stripeKeysSecretArn" it is closed (products are listed, nothing can be bought).
    // The Stripe secret is made by hand: {"secretKey": "sk_test_...", "webhookSecret": "whsec_..."} in Secrets
    // Manager, its ARN in cdk.json as "stripeKeysSecretArn".
    const auth0Domain = this.node.tryGetContext('auth0Domain') as string | undefined;
    const stripeKeysArn = this.node.tryGetContext('stripeKeysSecretArn') as string | undefined;
    const stripeKeys = stripeKeysArn ? secretsmanager.Secret.fromSecretCompleteArn(this, 'StripeKeys', stripeKeysArn) : undefined;
    const stripeSecrets: Record<string, ecs.Secret> = stripeKeys
      ? {
          Store__Stripe__SecretKey: ecs.Secret.fromSecretsManager(stripeKeys, 'secretKey'),
          Store__Stripe__WebhookSecret: ecs.Secret.fromSecretsManager(stripeKeys, 'webhookSecret'),
        }
      : {};

    // The API's access to the Auth0 tenant's users, for the launcher's account page (e-mail address, two-step sign-in,
    // deleting the account). Optional as well: without it the page shows the account and changes nothing at Auth0.
    // Scripts\Aws\SetupAuth0Accounts.ps1 makes the secret {"clientId": "...", "clientSecret": "...", "twoStep": "true"} and puts its ARN
    // in cdk.json as "auth0ManagementSecretArn".
    const auth0ManagementArn = this.node.tryGetContext('auth0ManagementSecretArn') as string | undefined;
    const auth0Management = auth0ManagementArn ? secretsmanager.Secret.fromSecretCompleteArn(this, 'Auth0Management', auth0ManagementArn) : undefined;
    const auth0Secrets: Record<string, ecs.Secret> = auth0Management
      ? {
          Auth0__Management__ClientId: ecs.Secret.fromSecretsManager(auth0Management, 'clientId'),
          Auth0__Management__ClientSecret: ecs.Secret.fromSecretsManager(auth0Management, 'clientSecret'),
          Auth0__Management__TwoStep: ecs.Secret.fromSecretsManager(auth0Management, 'twoStep'),
        }
      : {};

    // The bucket the launcher downloads from; problem reports lie in it under launcher/reports/, which is not public.
    const builds = s3.Bucket.fromBucketName(this, 'GameBuilds', 'vaesen-game-builds');
    const reportsPrefix = 'launcher/reports/';

    const api = new ecsPatterns.ApplicationLoadBalancedFargateService(this, 'Api', {
      cluster,
      cpu: 256,
      memoryLimitMiB: 512,
      desiredCount: 1,
      assignPublicIp: true,
      taskSubnets: { subnetType: ec2.SubnetType.PUBLIC },
      runtimePlatform: { cpuArchitecture: ecs.CpuArchitecture.X86_64, operatingSystemFamily: ecs.OperatingSystemFamily.LINUX },
      minHealthyPercent: 100,
      circuitBreaker: { rollback: true },
      domainName: props.apiDomainName,
      domainZone: zone,
      certificate: new acm.Certificate(this, 'ApiCertificate', {
        domainName: props.apiDomainName,
        validation: acm.CertificateValidation.fromDns(zone),
      }),
      redirectHTTP: true,
      taskImageOptions: {
        image: ecs.ContainerImage.fromAsset(path.join(repoRoot, 'VaesenAPI'), { platform: ecrAssets.Platform.LINUX_AMD64 }),
        containerPort: 8080,
        logDriver: ecs.LogDrivers.awsLogs({ streamPrefix: 'api', logRetention: logs.RetentionDays.ONE_MONTH }),
        environment: {
          // Development: the game still signs in through the dev login and the game servers have no machine
          // credentials. Access__Key is what keeps everyone else out until Auth0 is in place.
          ASPNETCORE_ENVIRONMENT: 'Development',
          Access__Key: readApiAccessKey(),
          AWS__Region: this.region,
          DataService__TableName: table.tableName,
          Sessions__Provider: 'GameLift',
          Sessions__GameLift__AliasId: alias.attrAliasId,
          Voice__Url: `wss://${props.voiceDomainName}`,
          Voice__ApiKey: voiceKeyName,
          // The store (api/store): the launcher's sign-in is an Auth0 token for the "Vaesen API", and the payment
          // page sends the buyer back to a page under the API's public address.
          Auth0__Domain: auth0Domain ?? '',
          Store__PublicUrl: `https://${props.apiDomainName}`,
          Support__ReportsBucket: builds.bucketName,
          Support__ReportsPrefix: reportsPrefix,
        },
        secrets: {
          Dev__SigningKey: ecs.Secret.fromSecretsManager(signingKey),
          Voice__ApiSecret: ecs.Secret.fromSecretsManager(voiceSecret),
          ...stripeSecrets,
          ...auth0Secrets,
        },
      },
    });
    api.targetGroup.configureHealthCheck({ path: '/health', healthyThresholdCount: 2, interval: cdk.Duration.seconds(15) });
    api.targetGroup.setAttribute('deregistration_delay.timeout_seconds', '15');

    table.grantReadWriteData(api.taskDefinition.taskRole);
    // Writing reports, also through the addresses it signs for the launcher, and removing a deleted account's.
    api.taskDefinition.taskRole.addToPrincipalPolicy(new iam.PolicyStatement({
      actions: ['s3:PutObject', 's3:DeleteObject'],
      resources: [builds.arnForObjects(`${reportsPrefix}*`)],
    }));
    api.taskDefinition.taskRole.addToPrincipalPolicy(new iam.PolicyStatement({
      actions: [
        'gamelift:DescribeGameSessions',
        'gamelift:DescribeGameSessionDetails',
        'gamelift:SearchGameSessions',
        'gamelift:CreateGameSession',
        'gamelift:CreatePlayerSession',
        'gamelift:CreatePlayerSessions',
        'gamelift:DescribePlayerSessions',
        'gamelift:ResolveAlias',
        'gamelift:DescribeAlias',
      ],
      resources: ['*'],
    }));

    // ---- Voice: one LiveKit server. Signalling goes through the load balancer (wss); sound goes straight to the
    // task's public address, which LiveKit finds for itself (use_external_ip).
    const runtimePlatform = { cpuArchitecture: ecs.CpuArchitecture.X86_64, operatingSystemFamily: ecs.OperatingSystemFamily.LINUX };
    const voiceTask = new ecs.FargateTaskDefinition(this, 'VoiceTask', { cpu: 512, memoryLimitMiB: 1024, runtimePlatform });
    voiceTask.addContainer('livekit', {
      image: ecs.ContainerImage.fromRegistry('livekit/livekit-server:v1.9'),
      // The key is written into the config here: the server takes its keys from a file or the config only.
      entryPoint: ['/bin/sh', '-c'],
      command: [
        'printf "port: 7880\\nrtc:\\n  tcp_port: 7881\\n  udp_port: 7882\\n  use_external_ip: true\\nkeys:\\n  %s: %s\\n" "$VOICE_KEY" "$VOICE_SECRET" > /tmp/livekit.yaml'
          + ' && exec /livekit-server --config /tmp/livekit.yaml',
      ],
      environment: { VOICE_KEY: voiceKeyName },
      secrets: { VOICE_SECRET: ecs.Secret.fromSecretsManager(voiceSecret) },
      portMappings: [
        { containerPort: 7880 },
        { containerPort: 7881 },
        { containerPort: 7882, protocol: ecs.Protocol.UDP },
      ],
      logging: ecs.LogDrivers.awsLogs({ streamPrefix: 'voice', logRetention: logs.RetentionDays.ONE_MONTH }),
    });
    const voice = new ecs.FargateService(this, 'Voice', {
      cluster,
      taskDefinition: voiceTask,
      desiredCount: 1,
      assignPublicIp: true,
      vpcSubnets: { subnetType: ec2.SubnetType.PUBLIC },
      // One server holds every room: never two at once. A deploy drops the calls that are on.
      minHealthyPercent: 0,
      maxHealthyPercent: 100,
      circuitBreaker: { rollback: true },
    });
    voice.connections.allowFromAnyIpv4(ec2.Port.udp(7882), 'Voice: sound');
    voice.connections.allowFromAnyIpv4(ec2.Port.tcp(7881), 'Voice: sound over TCP, where UDP is blocked');

    api.listener.addCertificates('VoiceCertificate', [
      new acm.Certificate(this, 'VoiceCertificate', {
        domainName: props.voiceDomainName,
        validation: acm.CertificateValidation.fromDns(zone),
      }),
    ]);
    api.listener.addTargets('VoiceTargets', {
      priority: 10,
      conditions: [elbv2.ListenerCondition.hostHeaders([props.voiceDomainName])],
      port: 7880,
      protocol: elbv2.ApplicationProtocol.HTTP,
      targets: [voice.loadBalancerTarget({ containerName: 'livekit', containerPort: 7880 })],
      healthCheck: { path: '/', healthyThresholdCount: 2, interval: cdk.Duration.seconds(15) },
      deregistrationDelay: cdk.Duration.seconds(15),
    });
    const loadBalancerAlias = route53.RecordTarget.fromAlias(new route53Targets.LoadBalancerTarget(api.loadBalancer));
    new route53.ARecord(this, 'VoiceRecord', { zone, recordName: props.voiceDomainName, target: loadBalancerAlias });

    // ---- NPC director: hears the players near each NPC, has Claude answer, speaks the reply (NpcDirector/) ------
    // What game servers send in X-Director-Key; Scripts\DeployServer.ps1 reads it from here for the fleet.
    const directorKey = new secretsmanager.Secret(this, 'DirectorKey', {
      secretName: 'vaesen-test/director-key',
      description: 'Vaesen (test): what game servers send the NPC director in X-Director-Key.',
      generateSecretString: { passwordLength: 48, excludePunctuation: true },
    });
    // The director's own accounts (Deepgram, Anthropic, ElevenLabs): put there by Scripts\Aws\SetDirectorKeys.ps1.
    const directorKeysArn = this.node.tryGetContext('directorKeysSecretArn') as string | undefined;
    if (!directorKeysArn) {
      throw new Error('Run Scripts\\Aws\\SetDirectorKeys.ps1, then put the ARN of the secret vaesen-test/npc-director-keys in cdk.json as "directorKeysSecretArn".');
    }
    const serviceKeys = secretsmanager.Secret.fromSecretCompleteArn(this, 'DirectorServiceKeys', directorKeysArn);

    const directorTask = new ecs.FargateTaskDefinition(this, 'DirectorTask', { cpu: 512, memoryLimitMiB: 1024, runtimePlatform });
    directorTask.addContainer('director', {
      image: ecs.ContainerImage.fromAsset(path.join(repoRoot, 'NpcDirector'), { platform: ecrAssets.Platform.LINUX_AMD64 }),
      environment: {
        LIVEKIT_URL: `wss://${props.voiceDomainName}`,
        LIVEKIT_API_KEY: voiceKeyName,
        VAESEN_API_URL: `https://${props.apiDomainName}`,
        VAESEN_API_KEY: readApiAccessKey(),
      },
      secrets: {
        LIVEKIT_API_SECRET: ecs.Secret.fromSecretsManager(voiceSecret),
        DIRECTOR_KEY: ecs.Secret.fromSecretsManager(directorKey),
        DEEPGRAM_API_KEY: ecs.Secret.fromSecretsManager(serviceKeys, 'DEEPGRAM_API_KEY'),
        ANTHROPIC_API_KEY: ecs.Secret.fromSecretsManager(serviceKeys, 'ANTHROPIC_API_KEY'),
        ELEVEN_API_KEY: ecs.Secret.fromSecretsManager(serviceKeys, 'ELEVEN_API_KEY'),
      },
      portMappings: [{ containerPort: 8765 }],
      logging: ecs.LogDrivers.awsLogs({ streamPrefix: 'director', logRetention: logs.RetentionDays.ONE_MONTH }),
    });
    const director = new ecs.FargateService(this, 'Director', {
      cluster,
      taskDefinition: directorTask,
      desiredCount: 1,
      assignPublicIp: true,
      vpcSubnets: { subnetType: ec2.SubnetType.PUBLIC },
      // It holds every conversation in memory: never two at once.
      minHealthyPercent: 0,
      maxHealthyPercent: 100,
      circuitBreaker: { rollback: true },
    });
    api.listener.addCertificates('DirectorCertificate', [
      new acm.Certificate(this, 'DirectorCertificate', {
        domainName: props.directorDomainName,
        validation: acm.CertificateValidation.fromDns(zone),
      }),
    ]);
    api.listener.addTargets('DirectorTargets', {
      priority: 20,
      conditions: [elbv2.ListenerCondition.hostHeaders([props.directorDomainName])],
      port: 8765,
      protocol: elbv2.ApplicationProtocol.HTTP,
      targets: [director.loadBalancerTarget({ containerName: 'director', containerPort: 8765 })],
      healthCheck: { path: '/health', healthyThresholdCount: 2, interval: cdk.Duration.seconds(15) },
      deregistrationDelay: cdk.Duration.seconds(15),
    });
    new route53.ARecord(this, 'DirectorRecord', { zone, recordName: props.directorDomainName, target: loadBalancerAlias });

    new cdk.CfnOutput(this, 'VoiceUrl', { value: `wss://${props.voiceDomainName}` });
    new cdk.CfnOutput(this, 'DirectorUrl', { value: `https://${props.directorDomainName}` });
    new cdk.CfnOutput(this, 'ApiUrl', { value: `https://${props.apiDomainName}` });
    new cdk.CfnOutput(this, 'TableName', { value: table.tableName });
    new cdk.CfnOutput(this, 'ServerAliasId', { value: alias.attrAliasId });
  }
}
