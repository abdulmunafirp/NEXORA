import { ArrowDownOutlined, ArrowUpOutlined, DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Button, Form, Select, Tag } from 'antd';
import { IconAction } from '@/shared/components/IconAction';
import { ApprovalLimits, type ApprovalRuleLevel, type ApproverRole } from '../../models/approvalModels';

interface RuleLevelEditorProps {
  readonly roles: readonly ApproverRole[];
  /** Levels of the saved rule (holder counts for the warning tags). */
  readonly saved: readonly ApprovalRuleLevel[];
}

interface LevelRowProps {
  readonly index: number;
  readonly count: number;
  readonly roleOptions: readonly { value: string; label: string }[];
  readonly holders: number | undefined;
  readonly move: (from: number, to: number) => void;
  readonly remove: (index: number) => void;
}

/** One level: its number, the approver role, a warning when the saved role has no holder, move and remove. */
function LevelRow({ index, count, roleOptions, holders, move, remove }: LevelRowProps) {
  return (
    <div className="flex items-start gap-2">
      <span className="pt-1 w-16 text-ink-muted">Level {index + 1}</span>
      <Form.Item name={[index, 'approverRoleId']} className="flex-1 mb-2!" rules={[{ required: true, message: 'Choose the approver role.' }]}>
        <Select showSearch optionFilterProp="label" placeholder="Approver role" aria-label={`Role of level ${index + 1}`} options={roleOptions as { value: string; label: string }[]} />
      </Form.Item>
      {holders === 0 && <Tag color="warning" className="mt-1">no active holder</Tag>}
      <IconAction title="Move up" icon={<ArrowUpOutlined />} disabled={index === 0} onClick={() => move(index, index - 1)} />
      <IconAction title="Move down" icon={<ArrowDownOutlined />} disabled={index === count - 1} onClick={() => move(index, index + 1)} />
      <IconAction title="Remove level" tone="danger" icon={<DeleteOutlined />} disabled={count === 1} onClick={() => remove(index)} />
    </div>
  );
}

/** Ordered approval levels (form list `levels`): 1 to the configured maximum, one role each; the same role may repeat. */
export function RuleLevelEditor({ roles, saved }: RuleLevelEditorProps) {
  const roleOptions = roles.map((r) => ({ value: r.id, label: r.name }));
  const holdersOf = (roleId: string | undefined) => saved.find((l) => l.approverRoleId === roleId)?.activeHolders;
  const form = Form.useFormInstance();
  return (
    <Form.List name="levels">
      {(fields, { add, remove, move }) => (
        <div className="flex flex-col">
          {fields.map((field, index) => (
            <LevelRow key={field.key} index={index} count={fields.length} roleOptions={roleOptions} move={move} remove={remove}
              holders={holdersOf(form.getFieldValue(['levels', index, 'approverRoleId']) as string | undefined)} />
          ))}
          <Button icon={<PlusOutlined />} className="self-start" disabled={fields.length >= ApprovalLimits.maxLevels} onClick={() => add({ approverRoleId: undefined })}>Add level</Button>
        </div>
      )}
    </Form.List>
  );
}
