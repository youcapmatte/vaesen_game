#!/usr/bin/env node
import * as cdk from 'aws-cdk-lib';
import { VaesenTestStack } from '../lib/vaesen-test-stack';

const app = new cdk.App();

// The test environment: what an installed client plays against. See README.md.
new VaesenTestStack(app, 'VaesenTest', {
  env: { account: '851725162772', region: 'eu-central-1' },
  description: 'Vaesen test environment: Vaesen.Api on ECS Fargate, its DynamoDB table, the GameLift alias it places worlds on, the voice server and the NPC director.',
  zoneName: 'norsegamingstudio.com',
  apiDomainName: 'vaesen-api.norsegamingstudio.com',
  voiceDomainName: 'vaesen-voice.norsegamingstudio.com',
  directorDomainName: 'vaesen-npc.norsegamingstudio.com',
  tableName: 'vaesen-test',
});
