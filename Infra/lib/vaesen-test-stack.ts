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
import * as gamelift from 'aws-cdk-lib/aws-gamelift';
import * as iam from 'aws-cdk-lib/aws-iam';
import * as logs from 'aws-cdk-lib/aws-logs';
import * as route53 from 'aws-cdk-lib/aws-route53';
import * as secretsmanager from 'aws-cdk-lib/aws-secretsmanager';

export interface VaesenTestStackProps extends cdk.StackProps {
  /** Route 53 hosted zone the API's address is a record in. */
  zoneName: string;
  apiDomainName: string;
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
        },
        secrets: {
          Dev__SigningKey: ecs.Secret.fromSecretsManager(signingKey),
        },
      },
    });
    api.targetGroup.configureHealthCheck({ path: '/health', healthyThresholdCount: 2, interval: cdk.Duration.seconds(15) });
    api.targetGroup.setAttribute('deregistration_delay.timeout_seconds', '15');

    table.grantReadWriteData(api.taskDefinition.taskRole);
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

    new cdk.CfnOutput(this, 'ApiUrl', { value: `https://${props.apiDomainName}` });
    new cdk.CfnOutput(this, 'TableName', { value: table.tableName });
    new cdk.CfnOutput(this, 'ServerAliasId', { value: alias.attrAliasId });
  }
}
